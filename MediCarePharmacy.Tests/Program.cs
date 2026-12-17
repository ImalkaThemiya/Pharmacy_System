using System.Reflection;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Auth;
using MediCarePharmacy.ViewModels.Dashboard;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

internal static class Program
{
    private static async Task<int> Main()
    {
        List<(string Name, Func<Task> Run)> tests =
        [
            ("PasswordHasher_ProducesValidEncodedHashWithinVarchar255", () =>
            {
                PasswordHasher hasher = new(iterations: 100_000);
                string hash = hasher.HashPassword("Correct-Horse-Battery-Staple!99");
                AssertTrue(!string.IsNullOrWhiteSpace(hash), "Hash should not be empty.");
                AssertTrue(hash.Length <= 255, "Hash must fit in VARCHAR(255).");
                AssertTrue(hash.StartsWith("PBKDF2-SHA256$v1$100000$", StringComparison.Ordinal), "Hash should use versioned PBKDF2-SHA256 format.");
                return Task.CompletedTask;
            }),
            ("PasswordHasher_IdenticalPasswordsProduceDifferentHashesDueToRandomSalt", () =>
            {
                PasswordHasher hasher = new(iterations: 100_000);
                string hash1 = hasher.HashPassword("Pharmacy!Passphrase#2026");
                string hash2 = hasher.HashPassword("Pharmacy!Passphrase#2026");
                AssertTrue(!string.Equals(hash1, hash2, StringComparison.Ordinal), "Random salt must yield distinct encoded hashes.");
                return Task.CompletedTask;
            }),
            ("PasswordHasher_CorrectPasswordPassesAndIncorrectPasswordFails", () =>
            {
                PasswordHasher hasher = new(iterations: 100_000);
                string longPassphrase = new string('A', 30) + " correct horse battery staple! " + new string('z', 20);
                AssertTrue(longPassphrase.Length >= 64, "Test passphrase should be >= 64 chars.");

                string hash = hasher.HashPassword(longPassphrase);
                AssertTrue(hasher.VerifyPassword(longPassphrase, hash, out bool needsRehash), "Correct passphrase must pass.");
                AssertTrue(!needsRehash, "Current-version hash should not require rehash.");
                AssertTrue(!hasher.VerifyPassword(longPassphrase + "x", hash), "Different password at >64 chars must fail (no truncation).");
                AssertTrue(!hasher.VerifyPassword("wrong-password", hash), "Wrong password must fail.");
                return Task.CompletedTask;
            }),
            ("PasswordHasher_DetectsLegacyIterationHashForUpgrade", () =>
            {
                PasswordHasher legacyHasher = new(iterations: 100_000);
                PasswordHasher currentHasher = new(iterations: 120_000);
                string legacyHash = legacyHasher.HashPassword("Secure-Passphrase-2026!");

                AssertTrue(currentHasher.VerifyPassword("Secure-Passphrase-2026!", legacyHash, out bool needsRehash), "Legacy hash must still verify.");
                AssertTrue(needsRehash, "Lower-iteration hash must flag needsRehash = true.");
                return Task.CompletedTask;
            }),
            ("PasswordHasher_InvalidOrMalformedStoredHashesDoNotCrash", () =>
            {
                PasswordHasher hasher = new(iterations: 100_000);
                string[] malformed =
                [
                    "",
                    "   ",
                    "not-a-hash",
                    "PBKDF2-SHA256$v1$100000$invalid_base64$also_bad",
                    "BCrypt$v1$10$abcd$efgh",
                    "PBKDF2-SHA256$v1$abc$AAAA$BBBB",
                    "PBKDF2-SHA256$v1$10$AQID$BAUG",
                    "PBKDF2-SHA256$v1$100000$" + Convert.ToBase64String(new byte[16]) + "$" + Convert.ToBase64String(new byte[8])
                ];

                foreach (string badHash in malformed)
                {
                    AssertTrue(!hasher.VerifyPassword("AnyPassword1234", badHash), $"Malformed hash '{badHash}' should safely return false.");
                    AssertTrue(!hasher.NeedsRehash(badHash), $"Malformed hash '{badHash}' should safely return NeedsRehash=false.");
                }

                AssertTrue(!hasher.VerifyPassword("AnyPassword1234", null!), "Null stored hash should safely return false.");
                AssertTrue(!hasher.VerifyPassword(null!, "PBKDF2-SHA256$v1$100000$AAAA$BBBB"), "Null password should safely return false.");
                return Task.CompletedTask;
            }),
            ("PasswordValidator_EnforcesRulesAndSupportsLongPassphrases", () =>
            {
                PasswordValidator validator = new();

                AssertTrue(!validator.ValidateNewPassword("").IsValid, "Empty password must fail.");
                AssertTrue(!validator.ValidateNewPassword("            ").IsValid, "Whitespace-only password must fail.");
                AssertTrue(!validator.ValidateNewPassword("ShortPass1!").IsValid, "11-char password must fail.");
                AssertTrue(!validator.ValidateNewPassword("password123456").IsValid, "Common weak password must fail.");
                AssertTrue(!validator.ValidateNewPassword("aaaaaaaaaaaa").IsValid, "Repeated-char password must fail.");
                AssertTrue(!validator.ValidateNewPassword("abcdefghijkl").IsValid, "Sequential password must fail.");
                AssertTrue(!validator.ValidateNewPassword("pharmacist01", "pharmacist01").IsValid, "Password matching username must fail.");
                AssertTrue(!validator.ValidatePasswordWithConfirmation("My-Strong-Passphrase!9", "Mismatch-Passphrase!9").IsValid, "Mismatched confirmation must fail.");
                AssertTrue(!validator.ValidatePasswordWithConfirmation("My-Strong-Passphrase!9", null).IsValid, "Null confirmation must fail.");

                PasswordValidationResult validPassphrase = validator.ValidatePasswordWithConfirmation(
                    "correct horse battery staple!",
                    "correct horse battery staple!",
                    "admin_user");
                AssertTrue(validPassphrase.IsValid, "Passphrase with spaces and special chars should pass.");

                string seventyCharPass = new string('x', 35) + "!" + new string('y', 34);
                AssertTrue(seventyCharPass.Length == 70, "Length should be 70.");
                AssertTrue(validator.ValidatePasswordWithConfirmation(seventyCharPass, seventyCharPass).IsValid, "70-char password (>= 64) should pass.");
                return Task.CompletedTask;
            }),
            ("AuthenticationService_RejectsInvalidCredentialsWithoutCreatingSession", async () =>
            {
                PasswordHasher hasher = new(iterations: 100_000);
                FakeAuthRepository authRepo = new();
                FakeRoleRepository roleRepo = new();
                SessionService session = new();

                Role adminRole = CreateRole(1, SystemRoleNames.Administrator, isActive: true);
                roleRepo.Add(adminRole);
                authRepo.Add(CreateAuthRecord(10, adminRole, "admin1", hasher.HashPassword("ValidPassphrase!2026"), isActive: true));

                AuthenticationService service = new(authRepo, roleRepo, hasher, session);

                AuthenticationResult wrongPass = await service.AuthenticateAsync("admin1", "WrongPassphrase!2026");
                AssertTrue(!wrongPass.IsSuccess, "Wrong password must fail.");
                AssertTrue(wrongPass.FailureReason == AuthenticationFailureReason.InvalidCredentials, "Failure reason should be InvalidCredentials.");
                AssertTrue(wrongPass.User is null, "User must be null on failure.");
                AssertTrue(!session.IsAuthenticated && session.CurrentSession is null, "Session must remain empty.");

                AuthenticationResult unknownUser = await service.AuthenticateAsync("unknown_user", "AnyPassphrase!2026");
                AssertTrue(!unknownUser.IsSuccess, "Unknown user must fail.");
                AssertTrue(unknownUser.FailureReason == AuthenticationFailureReason.InvalidCredentials, "Unknown user must return generic InvalidCredentials.");
                AssertTrue(string.Equals(wrongPass.Message, unknownUser.Message, StringComparison.Ordinal), "Error message must not disclose whether account exists.");
                AssertTrue(!session.IsAuthenticated, "Session must remain empty.");
            }),
            ("AuthenticationService_RejectsInactiveUsersAndInactiveRoles", async () =>
            {
                PasswordHasher hasher = new(iterations: 100_000);
                FakeAuthRepository authRepo = new();
                FakeRoleRepository roleRepo = new();
                SessionService session = new();

                Role activeRole = CreateRole(1, SystemRoleNames.Pharmacist, isActive: true);
                Role inactiveRole = CreateRole(2, SystemRoleNames.Cashier, isActive: false);
                roleRepo.Add(activeRole);
                roleRepo.Add(inactiveRole);

                authRepo.Add(CreateAuthRecord(11, activeRole, "inactive_user", hasher.HashPassword("ValidPassphrase!2026"), isActive: false));
                authRepo.Add(CreateAuthRecord(12, inactiveRole, "inactive_role_user", hasher.HashPassword("ValidPassphrase!2026"), isActive: true));

                AuthenticationService service = new(authRepo, roleRepo, hasher, session);

                AuthenticationResult inactiveUserResult = await service.AuthenticateAsync("inactive_user", "ValidPassphrase!2026");
                AssertTrue(!inactiveUserResult.IsSuccess, "Inactive user must be rejected.");
                AssertTrue(inactiveUserResult.FailureReason == AuthenticationFailureReason.InactiveAccount, "Should classify InactiveAccount.");
                AssertTrue(!session.IsAuthenticated, "Inactive user must not initialize session.");

                AuthenticationResult inactiveRoleResult = await service.AuthenticateAsync("inactive_role_user", "ValidPassphrase!2026");
                AssertTrue(!inactiveRoleResult.IsSuccess, "Inactive role must be rejected.");
                AssertTrue(inactiveRoleResult.FailureReason == AuthenticationFailureReason.InactiveRole, "Should classify InactiveRole.");
                AssertTrue(!session.IsAuthenticated, "Inactive role must not initialize session.");
            }),
            ("AuthenticationService_SuccessInitializesSessionUpgradesHashAndUpdatesLastLogin", async () =>
            {
                PasswordHasher legacyHasher = new(iterations: 100_000);
                PasswordHasher currentHasher = new(iterations: 120_000);
                FakeAuthRepository authRepo = new();
                FakeRoleRepository roleRepo = new();
                SessionService session = new();
                FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 17, 14, 0, 0, TimeSpan.Zero));

                int sessionChangedCount = 0;
                session.SessionChanged += (_, _) => sessionChangedCount++;

                Role pharmacistRole = CreateRole(2, SystemRoleNames.Pharmacist, isActive: true);
                roleRepo.Add(pharmacistRole);

                string originalHash = legacyHasher.HashPassword("Pharmacist!Passphrase#2026");
                authRepo.Add(CreateAuthRecord(25, pharmacistRole, "nimali", originalHash, isActive: true));

                AuthenticationService service = new(
                    authRepo,
                    roleRepo,
                    currentHasher,
                    session,
                    new LoginAttemptThrottler(timeProvider: timeProvider),
                    timeProvider);

                AuthenticationResult result = await service.AuthenticateAsync("nimali", "Pharmacist!Passphrase#2026");
                AssertTrue(result.IsSuccess, "Valid active user & role must succeed.");
                AssertTrue(result.User is not null && result.User.UserId == 25, "Result must carry safe User.");
                AssertTrue(session.IsAuthenticated && session.HasValidSession(), "Session must be active.");
                AssertTrue(session.UserId == 25, "Session UserId must match.");
                AssertTrue(session.Username == "nimali", "Session Username must match.");
                AssertTrue(session.FullName == "Test User nimali", "Session FullName must match.");
                AssertTrue(session.RoleId == 2, "Session RoleId must match.");
                AssertTrue(session.RoleName == SystemRoleNames.Pharmacist, "Session RoleName must match.");
                AssertTrue(session.AuthenticatedAtUtc == timeProvider.GetUtcNow().UtcDateTime, "Session timestamp must match.");
                AssertTrue(sessionChangedCount == 1, "SessionChanged must fire on initialization.");
                AssertTrue(authRepo.LastLoginUpdatedUserIds.Contains(25), "last_login_at must be updated.");
                AssertTrue(!string.Equals(authRepo.GetStoredHash(25), originalHash, StringComparison.Ordinal), "Legacy hash should be upgraded on successful sign-in.");

                session.ClearSession();
                AssertTrue(!session.IsAuthenticated && !session.HasValidSession(), "ClearSession must deactivate session.");
                AssertTrue(session.CurrentSession is null && session.GetCurrentUser() is null, "ClearSession must clear user data.");
                AssertTrue(session.UserId is null && session.Username is null && session.RoleName is null, "All session properties must be cleared.");
                AssertTrue(sessionChangedCount == 2, "SessionChanged must fire when session is cleared.");
            }),
            ("AuthenticationService_ThrottlesRepeatedFailuresAndRecoversAfterCooldown", async () =>
            {
                PasswordHasher hasher = new(iterations: 100_000);
                FakeAuthRepository authRepo = new();
                FakeRoleRepository roleRepo = new();
                SessionService session = new();
                FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 17, 14, 0, 0, TimeSpan.Zero));
                LoginAttemptThrottler throttler = new(maxFailedAttempts: 3, lockoutDuration: TimeSpan.FromSeconds(30), timeProvider: timeProvider);

                Role cashierRole = CreateRole(3, SystemRoleNames.Cashier, isActive: true);
                roleRepo.Add(cashierRole);
                authRepo.Add(CreateAuthRecord(30, cashierRole, "cashier1", hasher.HashPassword("Cashier!Passphrase#2026"), isActive: true));

                AuthenticationService service = new(authRepo, roleRepo, hasher, session, throttler, timeProvider);

                for (int i = 0; i < 3; i++)
                {
                    AuthenticationResult failed = await service.AuthenticateAsync("cashier1", "WrongPassphrase");
                    AssertTrue(failed.FailureReason == AuthenticationFailureReason.InvalidCredentials, "Initial failures should return InvalidCredentials.");
                }

                AuthenticationResult throttled = await service.AuthenticateAsync("cashier1", "Cashier!Passphrase#2026");
                AssertTrue(!throttled.IsSuccess && throttled.FailureReason == AuthenticationFailureReason.RateLimited, "4th attempt within window must be throttled.");
                AssertTrue(!session.IsAuthenticated, "Throttled attempt must not initialize session.");

                timeProvider.Advance(TimeSpan.FromSeconds(31));
                AuthenticationResult recovered = await service.AuthenticateAsync("cashier1", "Cashier!Passphrase#2026");
                AssertTrue(recovered.IsSuccess && session.IsAuthenticated, "Login should succeed after cooldown expires.");
            }),
            ("SessionService_PublicInterfaceCannotInitializeSession", () =>
            {
                MethodInfo? publicInit = typeof(ISessionService).GetMethod("InitializeSession");
                AssertTrue(publicInit is null, "ISessionService must not expose InitializeSession publicly.");
                AssertTrue(typeof(SessionService).GetMethod("InitializeSession", BindingFlags.Public | BindingFlags.Instance) is null,
                    "SessionService must not expose InitializeSession as a public instance method.");
                return Task.CompletedTask;
            }),
            ("AdministratorSetup_EmptyUsersTableAllowsSetupAndCreatesVerifiedAdmin", async () =>
            {
                FakeProvisioningStore store = new(adminRole: CreateRole(7, SystemRoleNames.Administrator, isActive: true));
                PasswordHasher hasher = new(iterations: 100_000);
                AdministratorSetupService service = new(store, hasher, new PasswordValidator());

                SystemInitializationCheckResult check = await service.CheckInitializationStatusAsync();
                AssertTrue(check.Status == SystemInitializationStatus.SetupRequired && check.RequiresSetup, "Empty users table with active Admin role should require setup.");

                AdministratorSetupResult result = await service.ProvisionFirstAdministratorAsync(new AdministratorSetupRequest
                {
                    FullName = "Imalka Pharmacy Admin",
                    Username = "imalka_admin",
                    Email = "admin@medicare.example",
                    Phone = "+94 11 234 5678",
                    Password = "Correct-Horse-Battery-Staple!2026",
                    ConfirmPassword = "Correct-Horse-Battery-Staple!2026"
                });

                AssertTrue(result.IsSuccess, "First-time Administrator provisioning should succeed.");
                AssertTrue(result.CreatedUser is not null, "CreatedUser should be returned.");
                AssertTrue(result.CreatedUser!.RoleId == 7 && result.CreatedUser.RoleName == SystemRoleNames.Administrator, "Role must resolve dynamically to Administrator.");
                AssertTrue(store.CommittedUsers.Count == 1, "Exactly one user should be committed.");
                AssertTrue(store.CommitCount == 1 && store.RollbackCount == 0, "Transaction should commit once with zero rollbacks.");

                string? storedHash = store.GetStoredPasswordHash(result.CreatedUser.UserId);
                AssertTrue(!string.IsNullOrEmpty(storedHash) && hasher.VerifyPassword("Correct-Horse-Battery-Staple!2026", storedHash!), "Stored password must be PBKDF2-SHA256 hash.");
            }),
            ("AdministratorSetup_ExistingActiveOrInactiveUsersPreventSetup", async () =>
            {
                Role adminRole = CreateRole(1, SystemRoleNames.Administrator, isActive: true);
                FakeProvisioningStore store = new(adminRole: adminRole);
                store.SeedCommittedUser(CreateAuthRecord(1, adminRole, "old_disabled_admin", "PBKDF2-SHA256$v1$100000$AAAA$BBBB", isActive: false));

                AdministratorSetupService service = new(store, new PasswordHasher(100_000), new PasswordValidator());

                SystemInitializationCheckResult check = await service.CheckInitializationStatusAsync();
                AssertTrue(check.Status == SystemInitializationStatus.AlreadyInitialized && !check.RequiresSetup,
                    "Inactive existing users must still mark system as AlreadyInitialized.");

                AdministratorSetupResult result = await service.ProvisionFirstAdministratorAsync(ValidSetupRequest("second_admin"));
                AssertTrue(!result.IsSuccess && result.FailureReason == SetupFailureReason.AlreadyInitialized,
                    "Provisioning must be rejected when any user exists.");
                AssertTrue(store.CommittedUsers.Count == 1, "No additional user may be created.");
            }),
            ("AdministratorSetup_ValidatesInputsMismatchUsernameAndEmail", async () =>
            {
                FakeProvisioningStore store = new(adminRole: CreateRole(1, SystemRoleNames.Administrator, isActive: true));
                AdministratorSetupService service = new(store, new PasswordHasher(100_000), new PasswordValidator());

                AdministratorSetupResult mismatch = await service.ProvisionFirstAdministratorAsync(new AdministratorSetupRequest
                {
                    FullName = "Admin Name",
                    Username = "valid_admin",
                    Password = "Correct-Horse-Battery-Staple!2026",
                    ConfirmPassword = "Different-Password!2026"
                });
                AssertTrue(!mismatch.IsSuccess && mismatch.FailureReason == SetupFailureReason.ValidationFailed, "Password mismatch must fail validation.");
                AssertTrue(mismatch.FieldErrors.ContainsKey(nameof(AdministratorSetupRequest.ConfirmPassword)), "ConfirmPassword error must be populated.");

                AdministratorSetupResult badUsername = await service.ProvisionFirstAdministratorAsync(new AdministratorSetupRequest
                {
                    FullName = "Admin Name",
                    Username = "ab",
                    Password = "Correct-Horse-Battery-Staple!2026",
                    ConfirmPassword = "Correct-Horse-Battery-Staple!2026"
                });
                AssertTrue(!badUsername.IsSuccess && badUsername.FieldErrors.ContainsKey(nameof(AdministratorSetupRequest.Username)), "Short username must fail.");

                AdministratorSetupResult spaceUsername = await service.ProvisionFirstAdministratorAsync(new AdministratorSetupRequest
                {
                    FullName = "Admin Name",
                    Username = "bad user",
                    Password = "Correct-Horse-Battery-Staple!2026",
                    ConfirmPassword = "Correct-Horse-Battery-Staple!2026"
                });
                AssertTrue(!spaceUsername.IsSuccess && spaceUsername.FieldErrors.ContainsKey(nameof(AdministratorSetupRequest.Username)), "Whitespace in username must fail.");

                AdministratorSetupResult badEmail = await service.ProvisionFirstAdministratorAsync(new AdministratorSetupRequest
                {
                    FullName = "Admin Name",
                    Username = "valid_admin",
                    Email = "not-an-email",
                    Password = "Correct-Horse-Battery-Staple!2026",
                    ConfirmPassword = "Correct-Horse-Battery-Staple!2026"
                });
                AssertTrue(!badEmail.IsSuccess && badEmail.FieldErrors.ContainsKey(nameof(AdministratorSetupRequest.Email)), "Invalid email must fail.");
                AssertTrue(store.CommittedUsers.Count == 0, "Invalid requests must never write to store.");
            }),
            ("AdministratorSetup_HandlesDatabaseFailureMissingAndInactiveAdminRole", async () =>
            {
                FakeProvisioningStore unavailableStore = new(adminRole: null) { SimulateDatabaseUnavailable = true };
                AdministratorSetupService unavailableService = new(unavailableStore, new PasswordHasher(100_000), new PasswordValidator());

                SystemInitializationCheckResult dbCheck = await unavailableService.CheckInitializationStatusAsync();
                AssertTrue(dbCheck.Status == SystemInitializationStatus.DatabaseUnavailable, "Database failure must report DatabaseUnavailable.");

                AdministratorSetupResult dbProvision = await unavailableService.ProvisionFirstAdministratorAsync(ValidSetupRequest("admin_one"));
                AssertTrue(!dbProvision.IsSuccess && dbProvision.FailureReason == SetupFailureReason.DatabaseUnavailable, "Database failure must abort provisioning safely.");

                FakeProvisioningStore missingRoleStore = new(adminRole: null);
                AdministratorSetupService missingRoleService = new(missingRoleStore, new PasswordHasher(100_000), new PasswordValidator());

                SystemInitializationCheckResult missingRoleCheck = await missingRoleService.CheckInitializationStatusAsync();
                AssertTrue(missingRoleCheck.Status == SystemInitializationStatus.AdministratorRoleMissingOrInactive, "Missing Admin role must be flagged.");

                AdministratorSetupResult missingRoleProvision = await missingRoleService.ProvisionFirstAdministratorAsync(ValidSetupRequest("admin_one"));
                AssertTrue(!missingRoleProvision.IsSuccess && missingRoleProvision.FailureReason == SetupFailureReason.MissingOrInactiveAdministratorRole,
                    "Missing Admin role must reject provisioning and roll back.");

                FakeProvisioningStore inactiveRoleStore = new(adminRole: CreateRole(1, SystemRoleNames.Administrator, isActive: false));
                AdministratorSetupService inactiveRoleService = new(inactiveRoleStore, new PasswordHasher(100_000), new PasswordValidator());

                SystemInitializationCheckResult inactiveRoleCheck = await inactiveRoleService.CheckInitializationStatusAsync();
                AssertTrue(inactiveRoleCheck.Status == SystemInitializationStatus.AdministratorRoleMissingOrInactive, "Inactive Admin role must be flagged.");

                AdministratorSetupResult inactiveRoleProvision = await inactiveRoleService.ProvisionFirstAdministratorAsync(ValidSetupRequest("admin_one"));
                AssertTrue(!inactiveRoleProvision.IsSuccess && inactiveRoleProvision.FailureReason == SetupFailureReason.MissingOrInactiveAdministratorRole,
                    "Inactive Admin role must reject provisioning.");
            }),
            ("AdministratorSetup_ConcurrentRequestsAllowOnlyOneAdministrator", async () =>
            {
                FakeProvisioningStore store = new(adminRole: CreateRole(4, SystemRoleNames.Administrator, isActive: true))
                {
                    SimulatedLockHoldDelay = TimeSpan.FromMilliseconds(40)
                };
                AdministratorSetupService service = new(store, new PasswordHasher(100_000), new PasswordValidator());

                Task<AdministratorSetupResult> req1 = Task.Run(() => service.ProvisionFirstAdministratorAsync(ValidSetupRequest("admin_first")));
                Task<AdministratorSetupResult> req2 = Task.Run(() => service.ProvisionFirstAdministratorAsync(ValidSetupRequest("admin_second")));

                AdministratorSetupResult[] results = await Task.WhenAll(req1, req2);

                int successCount = results.Count(r => r.IsSuccess);
                int alreadyInitializedCount = results.Count(r => !r.IsSuccess && r.FailureReason == SetupFailureReason.AlreadyInitialized);

                AssertTrue(successCount == 1, $"Expected exactly 1 winner under concurrent setup, got {successCount}.");
                AssertTrue(alreadyInitializedCount == 1, "Second concurrent request must see AlreadyInitialized after acquiring lock.");
                AssertTrue(store.CommittedUsers.Count == 1, "Only one Administrator row may be committed.");
            }),
            ("AdministratorSetup_TransactionRollsBackCleanlyAfterFailure", async () =>
            {
                FakeProvisioningStore store = new(adminRole: CreateRole(1, SystemRoleNames.Administrator, isActive: true))
                {
                    FailVerificationAfterInsert = true
                };
                AdministratorSetupService service = new(store, new PasswordHasher(100_000), new PasswordValidator());

                AdministratorSetupResult result = await service.ProvisionFirstAdministratorAsync(ValidSetupRequest("admin_rollback"));
                AssertTrue(!result.IsSuccess && result.FailureReason == SetupFailureReason.VerificationFailed, "Failed verification must fail setup.");
                AssertTrue(store.RollbackCount == 1 && store.CommitCount == 0, "Transaction must roll back and never commit.");
                AssertTrue(store.CommittedUsers.Count == 0, "Rolled back insert must leave 0 committed users.");
            }),
            ("FirstTimeSetupViewModel_ClearsSensitiveInputsOnCancelAndCompletion", () =>
            {
                FakeProvisioningStore store = new(adminRole: CreateRole(1, SystemRoleNames.Administrator, isActive: true));
                AdministratorSetupService service = new(store, new PasswordHasher(100_000), new PasswordValidator());
                FirstTimeSetupViewModel vm = new(service, new PasswordValidator())
                {
                    FullName = "Admin User",
                    Username = "admin_vm",
                    Password = "Correct-Horse-Battery-Staple!2026",
                    ConfirmPassword = "Correct-Horse-Battery-Staple!2026"
                };

                AssertTrue(vm.IsMinimumLengthMet && vm.IsPasswordPolicyMet && vm.IsConfirmationMatched, "Password indicators should update.");

                bool? closedResult = null;
                vm.RequestClose += (_, res) => closedResult = res;
                vm.CancelCommand.Execute(null);

                AssertTrue(closedResult == false, "CancelCommand must request close with false.");
                AssertTrue(string.IsNullOrEmpty(vm.Password) && string.IsNullOrEmpty(vm.ConfirmPassword), "Cancel must clear password fields.");
                return Task.CompletedTask;
            }),
            ("LoginViewModel_EmptyInputsShowInlineValidationAndDoNotCallAuth", async () =>
            {
                CountingAuthService authService = new();
                SessionService session = new();
                LoginViewModel vm = new(authService, session);

                await ExecuteAsyncCommand(vm, vm.SignInCommand);

                AssertTrue(authService.CallCount == 0, "Empty inputs must not invoke AuthenticationService.");
                AssertTrue(!string.IsNullOrEmpty(vm.UsernameError) && !string.IsNullOrEmpty(vm.PasswordError), "Inline field errors must be displayed.");
                AssertTrue(!session.IsAuthenticated, "Session must remain unauthenticated.");
            }),
            ("LoginViewModel_FailedAndDatabaseErrorsClearPasswordAndLeaveNoSession", async () =>
            {
                PasswordHasher hasher = new(100_000);
                FakeAuthRepository authRepo = new();
                FakeRoleRepository roleRepo = new();
                SessionService session = new();
                Role role = CreateRole(1, SystemRoleNames.Administrator, isActive: true);
                roleRepo.Add(role);
                authRepo.Add(CreateAuthRecord(1, role, "admin_user", hasher.HashPassword("ValidPassphrase!2026"), isActive: true));

                AuthenticationService authService = new(authRepo, roleRepo, hasher, session);
                LoginViewModel vm = new(authService, session)
                {
                    Username = "admin_user",
                    Password = "WrongPassword!2026"
                };

                int clearedEvents = 0;
                vm.SensitiveInputsCleared += (_, _) => clearedEvents++;

                await ExecuteAsyncCommand(vm, vm.SignInCommand);

                AssertTrue(!vm.LoginSucceeded && !session.IsAuthenticated, "Failed login must not succeed or create session.");
                AssertTrue(!string.IsNullOrEmpty(vm.ErrorMessage), "Generic invalid credentials error message must be shown.");
                AssertTrue(string.IsNullOrEmpty(vm.Password) && clearedEvents == 1, "Password must be cleared after submission.");

                ThrowingAuthService dbDownService = new();
                LoginViewModel dbVm = new(dbDownService, session)
                {
                    Username = "admin_user",
                    Password = "AnyPassword!2026"
                };
                await ExecuteAsyncCommand(dbVm, dbVm.SignInCommand);
                AssertTrue(!dbVm.LoginSucceeded && !string.IsNullOrEmpty(dbVm.ErrorMessage), "Database exception must yield safe error message.");
                AssertTrue(!dbVm.ErrorMessage.Contains("MySQL", StringComparison.Ordinal) || !dbVm.ErrorMessage.Contains("Password=", StringComparison.OrdinalIgnoreCase),
                    "Error message must never expose connection string secrets.");
            }),
            ("LoginViewModel_SuccessfulAuthInitializesSessionClearsPasswordAndClosesTrue", async () =>
            {
                PasswordHasher hasher = new(100_000);
                FakeAuthRepository authRepo = new();
                FakeRoleRepository roleRepo = new();
                SessionService session = new();
                Role role = CreateRole(2, SystemRoleNames.Pharmacist, isActive: true);
                roleRepo.Add(role);
                authRepo.Add(CreateAuthRecord(8, role, "kasun_p", hasher.HashPassword("Pharmacist!Passphrase#2026"), isActive: true));

                AuthenticationService authService = new(authRepo, roleRepo, hasher, session);
                LoginViewModel vm = new(authService, session)
                {
                    Username = "kasun_p",
                    Password = "Pharmacist!Passphrase#2026"
                };

                bool? closedResult = null;
                vm.RequestClose += (_, res) => closedResult = res;

                await ExecuteAsyncCommand(vm, vm.SignInCommand);

                AssertTrue(vm.LoginSucceeded && closedResult == true, "Successful login should close dialog with true.");
                AssertTrue(session.IsAuthenticated && session.UserId == 8 && session.RoleName == SystemRoleNames.Pharmacist,
                    "Session must be initialized with authenticated user.");
                AssertTrue(string.IsNullOrEmpty(vm.Password), "Password must be cleared after successful submission.");
            }),
            ("LoginViewModel_CancelClearsPasswordAndClosesFalse", () =>
            {
                SessionService session = new();
                LoginViewModel vm = new(new CountingAuthService(), session)
                {
                    Username = "someone",
                    Password = "SecretInput123!"
                };

                bool? closedResult = null;
                vm.RequestClose += (_, res) => closedResult = res;
                vm.CancelCommand.Execute(null);

                AssertTrue(closedResult == false && !vm.LoginSucceeded, "Cancel must close with false.");
                AssertTrue(string.IsNullOrEmpty(vm.Password), "Cancel must clear password.");
                AssertTrue(!session.IsAuthenticated, "Cancel must not create a session.");
                return Task.CompletedTask;
            }),
            ("MainViewModel_DisplaysAuthenticatedIdentityAndRestrictsNonAdminRoutes", () =>
            {
                SessionService session = new();
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(auth);

                // Unauthenticated shell must not fabricate a user and must block navigation
                MainViewModel unauthShell = new(nav, session, auth);
                AssertTrue(unauthShell.CurrentUserDisplayName == "Not Signed In", "Unauthenticated shell must not show fake user.");
                AssertTrue(unauthShell.CurrentUserInitials == "--", "Unauthenticated initials must be placeholder '--'.");
                AssertTrue(!unauthShell.NavigateCommand.CanExecute(NavigationKey.Dashboard), "Unauthenticated navigation must be blocked.");
                AssertTrue(unauthShell.NavigationItems.Count == 0, "Unauthenticated sidebar must show zero navigation items.");
                unauthShell.Detach();

                // Authenticated Cashier: displays full name, role, username, initials; blocks Users/Settings
                ((ISessionInitializer)session).InitializeSession(new User
                {
                    UserId = 15,
                    RoleId = 3,
                    RoleName = SystemRoleNames.Cashier,
                    IsRoleActive = true,
                    Username = "saman_c",
                    FullName = "Saman Perera",
                    IsActive = true
                }, DateTime.UtcNow);

                MainViewModel cashierShell = new(NavigationBootstrapper.CreateConfiguredNavigationService(auth), session, auth);
                AssertTrue(cashierShell.CurrentUserInitials == "SP", "Initials should derive from FullName.");
                AssertTrue(cashierShell.CurrentUserDisplayName == "Saman Perera", "DisplayName should show FullName.");
                AssertTrue(cashierShell.CurrentUserRole == "Cashier (@saman_c)", "Role area should show RoleName and Username.");
                AssertTrue(cashierShell.NavigateCommand.CanExecute(NavigationKey.Dashboard), "Cashier can access Dashboard.");
                AssertTrue(!cashierShell.NavigateCommand.CanExecute(NavigationKey.Users), "Non-admin must not access Users.");
                AssertTrue(!cashierShell.NavigateCommand.CanExecute(NavigationKey.Settings), "Non-admin must not access Settings.");
                cashierShell.Detach();

                // Authenticated Administrator: can access Users and Settings
                ((ISessionInitializer)session).InitializeSession(new User
                {
                    UserId = 1,
                    RoleId = 1,
                    RoleName = SystemRoleNames.Administrator,
                    IsRoleActive = true,
                    Username = "admin1",
                    FullName = "Imalka Themiya",
                    IsActive = true
                }, DateTime.UtcNow);

                MainViewModel adminShell = new(NavigationBootstrapper.CreateConfiguredNavigationService(auth), session, auth);
                AssertTrue(adminShell.CurrentUserInitials == "IT", "Admin initials should match.");
                AssertTrue(adminShell.NavigateCommand.CanExecute(NavigationKey.Users) && adminShell.NavigateCommand.CanExecute(NavigationKey.Settings),
                    "Administrator should be allowed to open Users and Settings.");
                adminShell.Detach();
                return Task.CompletedTask;
            }),
            ("Rbac_AdministratorHasFullPermissionsAndNavigation", () =>
            {
                SessionService session = new();
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);

                AssertTrue(auth.IsAuthenticated() && auth.IsInRole(SystemRole.Administrator), "Admin role should be active.");
                foreach (Permission permission in Enum.GetValues<Permission>())
                {
                    AssertTrue(auth.HasPermission(permission), $"Administrator should have permission {permission}.");
                }

                foreach (NavigationKey key in Enum.GetValues<NavigationKey>())
                {
                    AssertTrue(auth.CanAccessNavigation(key), $"Administrator should access navigation {key}.");
                }

                return Task.CompletedTask;
            }),
            ("Rbac_PharmacistPermissionsAndFinancialRestriction", () =>
            {
                SessionService session = new();
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(2, 2, SystemRoleNames.Pharmacist), DateTime.UtcNow);

                AssertTrue(auth.HasPermission(Permission.ManageMedicines), "Pharmacist can manage medicines.");
                AssertTrue(auth.HasPermission(Permission.AdjustStock), "Pharmacist can adjust stock.");
                AssertTrue(auth.HasPermission(Permission.ManageExpiry), "Pharmacist can manage expiry.");
                AssertTrue(auth.HasPermission(Permission.ManageSuppliers), "Pharmacist can manage suppliers.");
                AssertTrue(auth.HasPermission(Permission.ManagePurchases), "Pharmacist can manage purchases.");
                AssertTrue(auth.HasPermission(Permission.ReceiveStock), "Pharmacist can receive stock.");
                AssertTrue(auth.HasPermission(Permission.ViewInventoryReports), "Pharmacist can view inventory reports.");
                AssertTrue(auth.HasPermission(Permission.ViewPurchaseReports), "Pharmacist can view purchase reports.");
                AssertTrue(auth.HasPermission(Permission.ManageOwnProfile), "Pharmacist can manage own profile.");

                AssertTrue(!auth.HasPermission(Permission.ViewFinancialReports), "Pharmacist must NOT view financial reports.");
                AssertTrue(!auth.HasPermission(Permission.ManageUsers), "Pharmacist must NOT manage users.");
                AssertTrue(!auth.HasPermission(Permission.ManageApplicationSettings), "Pharmacist must NOT manage settings.");

                AssertTrue(auth.CanAccessNavigation(NavigationKey.Reports), "Pharmacist can open Reports (for inventory/purchase tabs).");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Users), "Pharmacist cannot access Users.");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Settings), "Pharmacist cannot access Settings.");

                DashboardViewModel dashboard = new(auth);
                AssertTrue(!dashboard.CanViewFinancialSummary && dashboard.TodaysSalesDisplay == "Restricted",
                    "Pharmacist dashboard must hide/restrict financial sales summary.");
                AssertTrue(dashboard.CanViewInventoryAlertsSummary && dashboard.CanViewMedicineCatalogSummary,
                    "Pharmacist dashboard should allow inventory and medicine summaries.");
                return Task.CompletedTask;
            }),
            ("Rbac_CashierPermissionsAndNavigationRestrictions", () =>
            {
                SessionService session = new();
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(3, 3, SystemRoleNames.Cashier), DateTime.UtcNow);

                AssertTrue(auth.HasPermission(Permission.AccessDashboard), "Cashier can access Dashboard.");
                AssertTrue(auth.HasPermission(Permission.ViewMedicines), "Cashier can view medicines.");
                AssertTrue(auth.HasPermission(Permission.ViewInventory), "Cashier can view sellable inventory.");
                AssertTrue(auth.HasPermission(Permission.ProcessSales), "Cashier can process sales.");
                AssertTrue(auth.HasPermission(Permission.ManageCustomers), "Cashier can manage customers.");
                AssertTrue(auth.HasPermission(Permission.ManagePayments), "Cashier can manage payments.");
                AssertTrue(auth.HasPermission(Permission.ManageOwnProfile), "Cashier can manage own profile.");

                AssertTrue(!auth.HasPermission(Permission.ManageMedicines), "Cashier must NOT manage medicines.");
                AssertTrue(!auth.HasPermission(Permission.AdjustStock), "Cashier must NOT adjust stock.");
                AssertTrue(!auth.HasPermission(Permission.ManageSuppliers), "Cashier must NOT manage suppliers.");
                AssertTrue(!auth.HasPermission(Permission.ManagePurchases), "Cashier must NOT manage purchases.");
                AssertTrue(!auth.HasPermission(Permission.ViewInventoryReports), "Cashier must NOT view inventory reports.");
                AssertTrue(!auth.HasPermission(Permission.ViewFinancialReports), "Cashier must NOT view financial reports.");
                AssertTrue(!auth.HasPermission(Permission.ManageUsers), "Cashier must NOT manage users.");

                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Suppliers), "Cashier sidebar hides Suppliers.");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Purchases), "Cashier sidebar hides Purchases.");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Users), "Cashier sidebar hides Users.");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Reports), "Cashier sidebar hides Reports.");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Settings), "Cashier sidebar hides Settings.");

                DashboardViewModel dashboard = new(auth);
                AssertTrue(!dashboard.CanViewFinancialSummary && dashboard.TodaysSalesDisplay == "Restricted",
                    "Cashier dashboard must restrict store-wide financial sales summary.");
                AssertTrue(!dashboard.CanViewInventoryAlertsSummary && dashboard.LowStockItemsDisplay == "Restricted",
                    "Cashier dashboard must restrict inventory adjustment alerts.");
                return Task.CompletedTask;
            }),
            ("Rbac_DeniesByDefaultForInvalidUnknownInactiveAndUndefinedPermissions", async () =>
            {
                SessionService session = new();
                FakeAccountStatusRevalidator revalidator = new();
                AuthorizationService auth = new(session, session, revalidator);

                // 1. Unauthenticated
                AssertTrue(!auth.IsAuthenticated() && !auth.HasPermission(Permission.AccessDashboard), "Unauthenticated must fail closed.");
                AssertThrew<AuthorizationDeniedException>(() => auth.RequirePermission(Permission.ProcessSales), "Unauthenticated RequirePermission must throw.");

                // 2. Unknown/invalid role (injected via mock ISessionService)
                FakeSessionService invalidRoleSession = new(CreateActiveUser(99, 99, "SuperHacker"));
                AuthorizationService invalidRoleAuth = new(invalidRoleSession, null, revalidator);
                AssertTrue(!invalidRoleAuth.IsAuthenticated() && invalidRoleAuth.GetAssignedPermissions().Count == 0,
                    "Unknown role must yield zero permissions and fail IsAuthenticated.");

                // 3. Undefined enum permission
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                AssertTrue(!auth.HasPermission((Permission)9999), "Undefined Permission enum must be denied even for Administrator.");

                // 4. Live DB revalidation catches deactivated user and clears session
                revalidator.NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.AccountOrRoleInactiveOrMissing);
                bool denied = false;
                try
                {
                    await auth.RequireAuthenticatedUserIdAsync(Permission.ManageUsers);
                }
                catch (AuthorizationDeniedException)
                {
                    denied = true;
                }

                AssertTrue(denied, "Inactive user/role on live revalidation must deny service operation.");
                AssertTrue(!session.IsAuthenticated, "Deactivated account revalidation must clear stale session.");

                // 5. Verification unavailable fails closed
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                revalidator.NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.VerificationUnavailable);
                bool failedClosed = false;
                try
                {
                    await auth.RequirePermissionAsync(Permission.AdjustStock);
                }
                catch (AuthorizationDeniedException)
                {
                    failedClosed = true;
                }

                AssertTrue(failedClosed, "Unavailable revalidation must fail closed.");

                // 6. Valid live revalidation returns session UserId
                User liveAdmin = CreateActiveUser(42, 1, SystemRoleNames.Administrator);
                ((ISessionInitializer)session).InitializeSession(liveAdmin, DateTime.UtcNow);
                revalidator.NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, liveAdmin);
                uint actorId = await auth.RequireAuthenticatedUserIdAsync(Permission.ManageUsers);
                AssertTrue(actorId == 42, "RequireAuthenticatedUserIdAsync must return verified session UserId.");
            }),
            ("Rbac_NavigationServiceBlocksDirectAndProgrammaticUnauthorizedNavigationAndRefreshesOnSessionChange", () =>
            {
                SessionService session = new();
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(auth);
                FakeDialogService dialogs = new();
                MainViewModel shell = new(nav, session, auth, dialogs);

                // Unauthenticated direct navigation must throw and deny
                AssertThrew<AuthorizationDeniedException>(() => nav.NavigateTo(NavigationKey.Users),
                    "Direct NavigateTo while unauthenticated must throw AuthorizationDeniedException.");

                // Login as Cashier -> sidebar updates dynamically
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(10, 3, SystemRoleNames.Cashier), DateTime.UtcNow);
                AssertTrue(shell.NavigationItems.Count == 5, $"Cashier should see 5 nav items, got {shell.NavigationItems.Count}.");
                AssertTrue(nav.CurrentKey == NavigationKey.Dashboard, "Shell should auto-navigate to Dashboard on login.");

                // Attempt direct programmatic navigation to restricted Users destination
                AssertThrew<AuthorizationDeniedException>(() => nav.NavigateTo(NavigationKey.Users),
                    "Cashier direct NavigateTo(Users) must throw AuthorizationDeniedException.");
                AssertTrue(nav.CurrentKey == NavigationKey.Dashboard, "CurrentKey must remain Dashboard after denied attempt.");

                // Attempt MainViewModel command invocation programmatically with restricted key
                shell.NavigateCommand.Execute(NavigationKey.Settings);
                AssertTrue(dialogs.AccessDeniedCallCount == 1, "Unauthorized command execution should show user-friendly access-denied dialog.");
                AssertTrue(shell.AccessDeniedFeedback == AuthorizationDeniedException.DefaultMessage, "Safe access-denied feedback should be set.");

                // Switch to Administrator -> sidebar expands and grants Users
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                AssertTrue(shell.NavigationItems.Count == 10, $"Administrator should see all 10 nav items, got {shell.NavigationItems.Count}.");
                shell.NavigateCommand.Execute(NavigationKey.Users);
                AssertTrue(nav.CurrentKey == NavigationKey.Users, "Administrator can open Users.");

                // Downgrade to Cashier while viewing Users -> shell kicks back to Dashboard and hides Users
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(10, 3, SystemRoleNames.Cashier), DateTime.UtcNow);
                AssertTrue(nav.CurrentKey == NavigationKey.Dashboard, "Session change revoking Users must redirect off Users.");
                AssertTrue(shell.NavigationItems.All(item => item.Key != NavigationKey.Users), "Users must be removed from sidebar.");

                // Clear session -> clears CurrentViewModel and empties sidebar
                session.ClearSession();
                AssertTrue(shell.NavigationItems.Count == 0 && shell.CurrentViewModel is null,
                    "Clearing session must clear navigation items and active view.");

                shell.Detach();
                return Task.CompletedTask;
            })
        ];

        int passed = 0;
        int failed = 0;

        foreach ((string name, Func<Task> run) in tests)
        {
            try
            {
                await run();
                passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
            }
        }

        Console.WriteLine($"Summary: {passed} passed, {failed} failed, {tests.Count} total.");
        return failed == 0 ? 0 : 1;
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static Role CreateRole(uint id, string name, bool isActive) => new()
    {
        RoleId = id,
        RoleName = name,
        Description = $"{name} role",
        IsActive = isActive,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };

    private static UserAuthRecord CreateAuthRecord(uint userId, Role role, string username, string passwordHash, bool isActive) => new()
    {
        UserId = userId,
        RoleId = role.RoleId,
        RoleName = role.RoleName,
        IsRoleActive = role.IsActive,
        Username = username,
        PasswordHash = passwordHash,
        FullName = $"Test User {username}",
        Email = $"{username}@example.com",
        Phone = "011-000-0000",
        IsActive = isActive,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };

    private sealed class FakeAuthRepository : IAuthRepository
    {
        private readonly Dictionary<string, UserAuthRecord> _byUsername = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<uint, UserAuthRecord> _byId = [];

        public HashSet<uint> LastLoginUpdatedUserIds { get; } = [];

        public void Add(UserAuthRecord record)
        {
            _byUsername[record.Username] = record;
            _byId[record.UserId] = record;
        }

        public string? GetStoredHash(uint userId) =>
            _byId.TryGetValue(userId, out UserAuthRecord? record) ? record.PasswordHash : null;

        public Task<UserAuthRecord?> GetAuthRecordByUsernameAsync(string username, CancellationToken cancellationToken = default)
        {
            _byUsername.TryGetValue(username.Trim(), out UserAuthRecord? record);
            return Task.FromResult(record);
        }

        public Task<bool> AnyUsersExistAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_byId.Count > 0);

        public Task<bool> AnyUsersExistForUpdateAsync(MySqlConnection connection, MySqlTransaction? transaction, CancellationToken cancellationToken = default) =>
            Task.FromResult(_byId.Count > 0);

        public Task<bool> UpdateLastLoginAsync(uint userId, CancellationToken cancellationToken = default)
        {
            LastLoginUpdatedUserIds.Add(userId);
            return Task.FromResult(_byId.ContainsKey(userId));
        }

        public Task<bool> UpdatePasswordHashAsync(uint userId, string newPasswordHash, CancellationToken cancellationToken = default)
        {
            if (!_byId.TryGetValue(userId, out UserAuthRecord? existing))
            {
                return Task.FromResult(false);
            }

            UserAuthRecord updated = new()
            {
                UserId = existing.UserId,
                RoleId = existing.RoleId,
                RoleName = existing.RoleName,
                IsRoleActive = existing.IsRoleActive,
                Username = existing.Username,
                PasswordHash = newPasswordHash,
                FullName = existing.FullName,
                Email = existing.Email,
                Phone = existing.Phone,
                IsActive = existing.IsActive,
                LastLoginAt = existing.LastLoginAt,
                CreatedAt = existing.CreatedAt,
                UpdatedAt = existing.UpdatedAt
            };

            Add(updated);
            return Task.FromResult(true);
        }

        public Task<bool> UpdatePasswordHashAsync(MySqlConnection connection, MySqlTransaction? transaction, uint userId, string newPasswordHash, CancellationToken cancellationToken = default) =>
            UpdatePasswordHashAsync(userId, newPasswordHash, cancellationToken);
    }

    private sealed class FakeRoleRepository : IRoleRepository
    {
        private readonly Dictionary<uint, Role> _roles = [];

        public void Add(Role role) => _roles[role.RoleId] = role;

        public Task<IReadOnlyList<Role>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Role>>(_roles.Values.ToList());

        public Task<IReadOnlyList<Role>> GetActiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Role>>(_roles.Values.Where(r => r.IsActive).ToList());

        public Task<Role?> GetByIdAsync(uint roleId, CancellationToken cancellationToken = default)
        {
            _roles.TryGetValue(roleId, out Role? role);
            return Task.FromResult(role);
        }

        public Task<Role?> GetByNameAsync(string roleName, CancellationToken cancellationToken = default) =>
            Task.FromResult(_roles.Values.FirstOrDefault(r => string.Equals(r.RoleName, roleName, StringComparison.OrdinalIgnoreCase)));

        public async Task<Role> GetSystemRoleAsync(SystemRole systemRole, CancellationToken cancellationToken = default) =>
            await GetByNameAsync(SystemRoleNames.ToRoleName(systemRole), cancellationToken)
            ?? throw new InvalidOperationException("Missing role.");

        public Task<Role> GetSystemRoleAsync(MySqlConnection connection, MySqlTransaction? transaction, SystemRole systemRole, CancellationToken cancellationToken = default) =>
            GetSystemRoleAsync(systemRole, cancellationToken);

        public Task<Role?> GetSystemRoleForUpdateAsync(MySqlConnection connection, MySqlTransaction? transaction, SystemRole systemRole, CancellationToken cancellationToken = default) =>
            GetByNameAsync(SystemRoleNames.ToRoleName(systemRole), cancellationToken);
    }

    private static AdministratorSetupRequest ValidSetupRequest(string username) => new()
    {
        FullName = $"Test {username}",
        Username = username,
        Email = $"{username}@medicare.example",
        Phone = "011-234-5678",
        Password = "Correct-Horse-Battery-Staple!2026",
        ConfirmPassword = "Correct-Horse-Battery-Staple!2026"
    };

    private sealed class FakeProvisioningStore : IProvisioningStore
    {
        private readonly SemaphoreSlim _roleLock = new(1, 1);
        private readonly Role? _adminRole;
        private readonly List<UserAuthRecord> _committedUsers = [];
        private uint _nextUserId = 1;

        public FakeProvisioningStore(Role? adminRole)
        {
            _adminRole = adminRole;
        }

        public bool SimulateDatabaseUnavailable { get; init; }

        public bool FailVerificationAfterInsert { get; init; }

        public TimeSpan SimulatedLockHoldDelay { get; init; } = TimeSpan.Zero;

        public int CommitCount { get; private set; }

        public int RollbackCount { get; private set; }

        public IReadOnlyList<UserAuthRecord> CommittedUsers => _committedUsers;

        public void SeedCommittedUser(UserAuthRecord user) => _committedUsers.Add(user);

        public string? GetStoredPasswordHash(uint userId) =>
            _committedUsers.FirstOrDefault(u => u.UserId == userId)?.PasswordHash;

        public Task<SystemInitializationCheckResult> CheckInitializationStatusAsync(CancellationToken cancellationToken = default)
        {
            if (SimulateDatabaseUnavailable)
            {
                return Task.FromResult(new SystemInitializationCheckResult(
                    SystemInitializationStatus.DatabaseUnavailable,
                    "Simulated database unavailable."));
            }

            if (_committedUsers.Count > 0)
            {
                return Task.FromResult(new SystemInitializationCheckResult(
                    SystemInitializationStatus.AlreadyInitialized,
                    "Already initialized."));
            }

            if (_adminRole is null || !_adminRole.IsActive)
            {
                return Task.FromResult(new SystemInitializationCheckResult(
                    SystemInitializationStatus.AdministratorRoleMissingOrInactive,
                    "Administrator role missing or inactive."));
            }

            return Task.FromResult(new SystemInitializationCheckResult(
                SystemInitializationStatus.SetupRequired,
                "Setup required."));
        }

        public async Task<AdministratorSetupResult> ExecuteAtomicProvisioningAsync(
            Func<IProvisioningTransactionScope, Task<AdministratorSetupResult>> work,
            CancellationToken cancellationToken = default)
        {
            if (SimulateDatabaseUnavailable)
            {
                return AdministratorSetupResult.Failed(
                    SetupFailureReason.DatabaseUnavailable,
                    "Simulated database unavailable.");
            }

            await using FakeScope scope = new(this);
            try
            {
                AdministratorSetupResult result = await work(scope).ConfigureAwait(false);
                if (!result.IsSuccess && !scope.IsCompleted)
                {
                    await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return result;
            }
            catch
            {
                if (!scope.IsCompleted)
                {
                    await scope.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }

                throw;
            }
        }

        private sealed class FakeScope : IProvisioningTransactionScope
        {
            private readonly FakeProvisioningStore _owner;
            private readonly List<UserAuthRecord> _uncommittedInserts = [];
            private bool _holdsLock;

            public FakeScope(FakeProvisioningStore owner)
            {
                _owner = owner;
            }

            public bool IsCompleted { get; private set; }

            public async Task<Role?> LockAdministratorRoleAsync(CancellationToken cancellationToken = default)
            {
                await _owner._roleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                _holdsLock = true;
                if (_owner.SimulatedLockHoldDelay > TimeSpan.Zero)
                {
                    await Task.Delay(_owner.SimulatedLockHoldDelay, cancellationToken).ConfigureAwait(false);
                }

                return _owner._adminRole;
            }

            public Task<bool> AnyUsersExistAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(_owner._committedUsers.Count + _uncommittedInserts.Count > 0);

            public Task<uint> CreateAdministratorAsync(NewUserRecord record, CancellationToken cancellationToken = default)
            {
                uint newId = _owner._nextUserId++;
                _uncommittedInserts.Add(new UserAuthRecord
                {
                    UserId = newId,
                    RoleId = record.RoleId,
                    RoleName = _owner._adminRole?.RoleName ?? SystemRoleNames.Administrator,
                    IsRoleActive = _owner._adminRole?.IsActive ?? false,
                    Username = record.Username,
                    PasswordHash = record.PasswordHash,
                    FullName = record.FullName,
                    Email = record.Email,
                    Phone = record.Phone,
                    IsActive = record.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
                return Task.FromResult(newId);
            }

            public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default)
            {
                if (_owner.FailVerificationAfterInsert)
                {
                    return Task.FromResult<User?>(null);
                }

                UserAuthRecord? found = _uncommittedInserts.FirstOrDefault(u => u.UserId == userId)
                    ?? _owner._committedUsers.FirstOrDefault(u => u.UserId == userId);

                return Task.FromResult(found?.ToSafeUser());
            }

            public Task CommitAsync(CancellationToken cancellationToken = default)
            {
                if (IsCompleted)
                {
                    return Task.CompletedTask;
                }

                _owner._committedUsers.AddRange(_uncommittedInserts);
                _uncommittedInserts.Clear();
                _owner.CommitCount++;
                IsCompleted = true;
                ReleaseLock();
                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken = default)
            {
                if (IsCompleted)
                {
                    return Task.CompletedTask;
                }

                _uncommittedInserts.Clear();
                _owner.RollbackCount++;
                IsCompleted = true;
                ReleaseLock();
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync()
            {
                ReleaseLock();
                return ValueTask.CompletedTask;
            }

            private void ReleaseLock()
            {
                if (_holdsLock)
                {
                    _holdsLock = false;
                    _owner._roleLock.Release();
                }
            }
        }
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public FakeTimeProvider(DateTimeOffset initialUtcNow)
        {
            _utcNow = initialUtcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private static async Task ExecuteAsyncCommand(BaseViewModel viewModel, System.Windows.Input.ICommand command)
    {
        command.Execute(null);
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        await Task.Delay(50).ConfigureAwait(false);
        while (viewModel.IsBusy && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class CountingAuthService : IAuthenticationService
    {
        public int CallCount { get; private set; }

        public Task<AuthenticationResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(AuthenticationResult.Failed(AuthenticationFailureReason.InvalidCredentials, "Invalid username or password."));
        }
    }

    private sealed class ThrowingAuthService : IAuthenticationService
    {
        public Task<AuthenticationResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated internal error.");
    }

    private static User CreateActiveUser(uint userId, uint roleId, string roleName) => new()
    {
        UserId = userId,
        RoleId = roleId,
        RoleName = roleName,
        IsRoleActive = true,
        Username = $"user_{userId}",
        FullName = $"Test {roleName}",
        IsActive = true
    };

    private static void AssertThrew<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException(message);
    }

    private sealed class FakeAccountStatusRevalidator : IAccountStatusRevalidator
    {
        public AccountRevalidationResult? NextResult { get; set; }

        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default)
        {
            if (NextResult is not null)
            {
                return Task.FromResult(NextResult);
            }

            return Task.FromResult(new AccountRevalidationResult(
                AccountRevalidationOutcome.Valid,
                CreateActiveUser(userId, 1, SystemRoleNames.Administrator)));
        }
    }

    private sealed class FakeSessionService : ISessionService
    {
        private readonly User _user;

        public FakeSessionService(User user)
        {
            _user = user;
        }

        public bool IsAuthenticated => true;

        public AuthenticatedSession? CurrentSession => null;

        public uint? UserId => _user.UserId;

        public string? Username => _user.Username;

        public string? FullName => _user.FullName;

        public uint? RoleId => _user.RoleId;

        public string? RoleName => _user.RoleName;

        public DateTime? AuthenticatedAtUtc => DateTime.UtcNow;

        public event EventHandler? SessionChanged { add { } remove { } }

        public User? GetCurrentUser() => _user;

        public bool HasValidSession() => true;

        public void ClearSession() { }
    }

    private sealed class FakeDialogService : IDialogService
    {
        public int AccessDeniedCallCount { get; private set; }

        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) =>
            false;

        public void ShowAccessDenied(string? message = null) => AccessDeniedCallCount++;
    }
}
