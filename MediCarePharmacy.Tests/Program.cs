using System.IO;
using System.Reflection;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Admin;
using MediCarePharmacy.ViewModels.Auth;
using MediCarePharmacy.ViewModels.Dashboard;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.WriteLine("=== MediCarePharmacy Member 01 (Auth & Admin) Automated Test Suite ===");
        int member1Exit = RunMember1TestsAsync().GetAwaiter().GetResult();

        bool runIntegration = args.Any(a => a.Equals("--integration", StringComparison.OrdinalIgnoreCase));

        List<(string Name, bool Passed, string Details)> results = new();
        void Record(string name, bool passed, string details)
        {
            results.Add((name, passed, details));
            Console.WriteLine($"  [{(passed ? "PASS" : "FAIL")}] {name}{(passed ? string.Empty : $" -> {details}")}");
        }

        Console.WriteLine("\n=== MediCarePharmacy Member 02 (Inventory) Automated Test Suite ===");
        Console.WriteLine("\n-- Unit Tests (In-Memory, No Database Required) --");
        InventoryUnitTests.RunAllAsync(Record).GetAwaiter().GetResult();

        Console.WriteLine("\n-- WPF Layout & Binding Smoke Tests (1024x680 & 1440x900) --");
        WpfLayoutSmokeTests.RunAll(Record);

        if (runIntegration)
        {
            Console.WriteLine("\n-- Isolated MySQL Integration Tests (Database: medicare_pharmacy_test) --");
            IsolatedMySqlIntegrationTests.RunAllAsync(Record).GetAwaiter().GetResult();
        }
        else
        {
            Console.WriteLine("\n-- Isolated MySQL Integration Tests: SKIPPED (pass --integration to run against medicare_pharmacy_test) --");
        }

        int passedCount = results.Count(r => r.Passed);
        int failedCount = results.Count(r => !r.Passed);
        Console.WriteLine($"Member 02 Summary: {passedCount} passed, {failedCount} failed, {results.Count} total executed.");

        List<(string Name, bool Passed, string Details)> member3Results = new();
        void RecordMember3(string name, bool passed, string details)
        {
            member3Results.Add((name, passed, details));
            Console.WriteLine($"  [{(passed ? "PASS" : "FAIL")}] {name}{(passed ? string.Empty : $" -> {details}")}");
        }

        Console.WriteLine("\n=== MediCarePharmacy Member 03 (Purchasing Foundation, Supplier, Entry, Receiving, History, Reports & Dashboard) Automated Test Suite ===");
        PurchasingFoundationUnitTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();
        SupplierManagementUnitTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();
        PurchaseEntryUnitTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();
        PurchaseProcessingUnitTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();
        PurchaseHistoryUnitTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();
        PurchaseReportsUnitTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();
        PurchaseDashboardUnitTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();

        if (runIntegration)
        {
            Console.WriteLine("\n-- Member 03 Isolated MySQL Integration Tests (Database: medicare_pharmacy_test) --");
            SupplierIsolatedMySqlIntegrationTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();
            PurchaseIsolatedMySqlIntegrationTests.RunAllAsync(RecordMember3).GetAwaiter().GetResult();
        }
        else
        {
            Console.WriteLine("\n-- Member 03 Isolated MySQL Integration Tests: SKIPPED (pass --integration to run against medicare_pharmacy_test) --");
        }

        int member3Passed = member3Results.Count(r => r.Passed);
        int member3Failed = member3Results.Count(r => !r.Passed);
        Console.WriteLine($"Member 03 Summary: {member3Passed} passed, {member3Failed} failed, {member3Results.Count} total executed.");

        List<(string Name, bool Passed, string Details)> member4Results = new();
        void RecordMember4(string name, bool passed, string details)
        {
            member4Results.Add((name, passed, details));
            Console.WriteLine($"  [{(passed ? "PASS" : "FAIL")}] {name}{(passed ? string.Empty : $" -> {details}")}");
        }

        Console.WriteLine("\n=== MediCarePharmacy Member 04 (Sales Foundation, Customers, POS, Checkout, History/Void & Financial Reports) Automated Test Suite ===");
        SalesFoundationUnitTests.RunAllAsync(RecordMember4).GetAwaiter().GetResult();
        CustomerManagementUnitTests.RunAllAsync(RecordMember4).GetAwaiter().GetResult();
        PosCartAndBillingUnitTests.RunAllAsync(RecordMember4).GetAwaiter().GetResult();
        SalesHistoryAndVoidUnitTests.RunAllAsync(RecordMember4).GetAwaiter().GetResult();
        FinancialReportsUnitTests.RunAllAsync(RecordMember4).GetAwaiter().GetResult();

        if (runIntegration)
        {
            Console.WriteLine("\n-- Member 04 Isolated MySQL Integration Tests (Database: medicare_pharmacy_test) --");
            CustomerIsolatedMySqlIntegrationTests.RunAllAsync(RecordMember4).GetAwaiter().GetResult();
            SaleCheckoutIsolatedMySqlIntegrationTests.RunAllAsync(RecordMember4).GetAwaiter().GetResult();
            FinancialReportsIsolatedMySqlIntegrationTests.RunAllAsync(RecordMember4).GetAwaiter().GetResult();
        }
        else
        {
            Console.WriteLine("\n-- Member 04 Isolated MySQL Integration Tests: SKIPPED (pass --integration to run against medicare_pharmacy_test) --");
        }

        int member4Passed = member4Results.Count(r => r.Passed);
        int member4Failed = member4Results.Count(r => !r.Passed);
        Console.WriteLine($"Member 04 Summary: {member4Passed} passed, {member4Failed} failed, {member4Results.Count} total executed.");

        List<(string Name, bool Passed, string Details)> invMgrResults = new();
        void RecordInvMgr(string name, bool passed, string details)
        {
            invMgrResults.Add((name, passed, details));
            Console.WriteLine($"  [{(passed ? "PASS" : "FAIL")}] {name}{(passed ? string.Empty : $" -> {details}")}");
        }

        Console.WriteLine("\n=== MediCarePharmacy Inventory Manager (4th Role) & Role Dashboards Automated Test Suite ===");
        InventoryManagerRoleTests.RunUnitTestsAsync(RecordInvMgr).GetAwaiter().GetResult();
        RoleDashboardTests.RunUnitTestsAsync(RecordInvMgr).GetAwaiter().GetResult();

        if (runIntegration)
        {
            Console.WriteLine("\n-- 4-Role & Dashboard Isolated MySQL Integration Tests (Database: medicare_pharmacy_test) --");
            InventoryManagerRoleTests.RunIntegrationTestsAsync(RecordInvMgr).GetAwaiter().GetResult();
            RoleDashboardTests.RunIntegrationTestsAsync(RecordInvMgr).GetAwaiter().GetResult();
        }
        else
        {
            Console.WriteLine("\n-- Inventory Manager Isolated MySQL Integration Tests: SKIPPED (pass --integration to run against medicare_pharmacy_test) --");
        }

        int invMgrPassed = invMgrResults.Count(r => r.Passed);
        int invMgrFailed = invMgrResults.Count(r => !r.Passed);
        Console.WriteLine($"Inventory Manager Role Summary: {invMgrPassed} passed, {invMgrFailed} failed, {invMgrResults.Count} total executed.");

        return (member1Exit == 0 && failedCount == 0 && member3Failed == 0 && member4Failed == 0 && invMgrFailed == 0) ? 0 : 1;
    }

    private static async Task<int> RunMember1TestsAsync()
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

                AssertTrue(auth.HasPermission(Permission.AccessDashboard), "Pharmacist can access Dashboard.");
                AssertTrue(auth.HasPermission(Permission.ViewMedicines), "Pharmacist can view medicines.");
                AssertTrue(auth.HasPermission(Permission.ManageMedicines), "Pharmacist can manage medicines.");
                AssertTrue(auth.HasPermission(Permission.ManageCategories), "Pharmacist can manage categories.");
                AssertTrue(auth.HasPermission(Permission.ViewInventory), "Pharmacist can monitor inventory.");
                AssertTrue(auth.HasPermission(Permission.ManageInventory), "Pharmacist can manage permissible batch metadata.");
                AssertTrue(auth.HasPermission(Permission.ProcessSales), "Pharmacist can process sales.");
                AssertTrue(auth.HasPermission(Permission.ManageCustomers), "Pharmacist can manage customers.");
                AssertTrue(auth.HasPermission(Permission.ManagePayments), "Pharmacist can manage payments.");
                AssertTrue(auth.HasPermission(Permission.ViewInventoryReports), "Pharmacist can view inventory reports.");
                AssertTrue(auth.HasPermission(Permission.ManageOwnProfile), "Pharmacist can manage own profile.");

                AssertTrue(!auth.HasPermission(Permission.AdjustStock), "Pharmacist must NOT perform stock adjustments.");
                AssertTrue(!auth.HasPermission(Permission.ManageExpiry), "Pharmacist must NOT dispose expired stock.");
                AssertTrue(!auth.HasPermission(Permission.ManageSuppliers), "Pharmacist must NOT manage suppliers.");
                AssertTrue(!auth.HasPermission(Permission.ManagePurchases), "Pharmacist must NOT manage purchases.");
                AssertTrue(!auth.HasPermission(Permission.ReceiveStock), "Pharmacist must NOT receive purchase stock.");
                AssertTrue(!auth.HasPermission(Permission.ViewPurchaseReports), "Pharmacist must NOT view purchase reports.");
                AssertTrue(!auth.HasPermission(Permission.ViewFinancialReports), "Pharmacist must NOT view financial reports.");
                AssertTrue(!auth.HasPermission(Permission.VoidSales), "Pharmacist must NOT void sales.");
                AssertTrue(!auth.HasPermission(Permission.ManageUsers), "Pharmacist must NOT manage users.");
                AssertTrue(!auth.HasPermission(Permission.ManageApplicationSettings), "Pharmacist must NOT manage settings.");

                AssertTrue(auth.CanAccessNavigation(NavigationKey.Inventory), "Pharmacist can monitor Inventory.");
                AssertTrue(auth.CanAccessNavigation(NavigationKey.Reports), "Pharmacist can open Reports (Inventory tab only).");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Suppliers), "Pharmacist cannot access Suppliers.");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Purchases), "Pharmacist cannot access Purchases.");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Users), "Pharmacist cannot access Users.");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Settings), "Pharmacist cannot access Settings.");

                DashboardViewModel dashboard = new(auth);
                AssertTrue(!dashboard.CanViewFinancialSummary && dashboard.TodaysSalesDisplay == "Restricted",
                    "Pharmacist dashboard must hide/restrict financial sales summary.");
                AssertTrue(!dashboard.CanViewPurchasingDashboard,
                    "Pharmacist dashboard must hide purchasing overview.");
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
                AssertTrue(auth.HasPermission(Permission.ViewMedicines), "Cashier can view medicines for sales lookup.");
                AssertTrue(auth.HasPermission(Permission.ProcessSales), "Cashier can process sales.");
                AssertTrue(auth.HasPermission(Permission.ManageCustomers), "Cashier can manage customers.");
                AssertTrue(auth.HasPermission(Permission.ManagePayments), "Cashier can manage payments.");
                AssertTrue(auth.HasPermission(Permission.ManageOwnProfile), "Cashier can manage own profile.");

                AssertTrue(!auth.HasPermission(Permission.ViewInventory), "Cashier must NOT access Inventory management.");
                AssertTrue(!auth.HasPermission(Permission.ManageInventory), "Cashier must NOT manage inventory.");
                AssertTrue(!auth.HasPermission(Permission.ManageMedicines), "Cashier must NOT manage medicines.");
                AssertTrue(!auth.HasPermission(Permission.ManageCategories), "Cashier must NOT manage categories.");
                AssertTrue(!auth.HasPermission(Permission.AdjustStock), "Cashier must NOT adjust stock.");
                AssertTrue(!auth.HasPermission(Permission.ManageExpiry), "Cashier must NOT dispose expired stock.");
                AssertTrue(!auth.HasPermission(Permission.ManageSuppliers), "Cashier must NOT manage suppliers.");
                AssertTrue(!auth.HasPermission(Permission.ManagePurchases), "Cashier must NOT manage purchases.");
                AssertTrue(!auth.HasPermission(Permission.ReceiveStock), "Cashier must NOT receive stock.");
                AssertTrue(!auth.HasPermission(Permission.ViewInventoryReports), "Cashier must NOT view inventory reports.");
                AssertTrue(!auth.HasPermission(Permission.ViewPurchaseReports), "Cashier must NOT view purchase reports.");
                AssertTrue(!auth.HasPermission(Permission.ViewFinancialReports), "Cashier must NOT view financial reports.");
                AssertTrue(!auth.HasPermission(Permission.VoidSales), "Cashier must NOT void sales.");
                AssertTrue(!auth.HasPermission(Permission.ManageUsers), "Cashier must NOT manage users.");
                AssertTrue(!auth.HasPermission(Permission.ManageApplicationSettings), "Cashier must NOT manage settings.");

                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Medicines), "Cashier sidebar hides Medicines admin page (lookup via POS).");
                AssertTrue(!auth.CanAccessNavigation(NavigationKey.Inventory), "Cashier sidebar hides Inventory.");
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

                // Login as Cashier -> sidebar updates dynamically (Dashboard, SalesPos, Customers)
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(10, 3, SystemRoleNames.Cashier), DateTime.UtcNow);
                AssertTrue(shell.NavigationItems.Count == 3, $"Cashier should see 3 nav items, got {shell.NavigationItems.Count}.");
                AssertTrue(nav.CurrentKey == NavigationKey.Dashboard, "Shell should auto-navigate to Dashboard on login.");

                // Attempt direct programmatic navigation to restricted Medicines, Inventory & Users destinations
                AssertThrew<AuthorizationDeniedException>(() => nav.NavigateTo(NavigationKey.Medicines),
                    "Cashier direct NavigateTo(Medicines) must throw AuthorizationDeniedException.");
                AssertThrew<AuthorizationDeniedException>(() => nav.NavigateTo(NavigationKey.Inventory),
                    "Cashier direct NavigateTo(Inventory) must throw AuthorizationDeniedException.");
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
            }),
            ("UserManagement_LoadSearchFilterAndSummaryStatistics", async () =>
            {
                FakeUserManagementStore store = CreateSeededUserStore();
                SessionService session = new();
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                UserManagementService service = new(store, auth, new PasswordHasher(100_000), new PasswordValidator());

                UserListResult allResult = await service.LoadUsersAsync();
                AssertTrue(allResult.IsSuccess && allResult.Users.Count == 4, "Should load all 4 seeded users.");
                AssertTrue(allResult.Summary.TotalUsers == 4 && allResult.Summary.ActiveUsers == 3 && allResult.Summary.InactiveUsers == 1 && allResult.Summary.AdministratorCount == 2,
                    "Summary counts must match real stored users.");

                UserListResult searchResult = await service.LoadUsersAsync(new UserSearchFilter { SearchText = "pharmacist_one" });
                AssertTrue(searchResult.IsSuccess && searchResult.Users.Count == 1 && searchResult.Users[0].Username == "pharmacist_one",
                    "Search must filter by username.");
                AssertTrue(searchResult.Summary.TotalUsers == 4, "Summary statistics must remain consistent across filtered views.");

                UserListResult roleFilter = await service.LoadUsersAsync(new UserSearchFilter { RoleId = 3, IsActive = false });
                AssertTrue(roleFilter.IsSuccess && roleFilter.Users.Count == 1 && !roleFilter.Users[0].IsActive,
                    "Role + status filter must match inactive cashier.");
            }),
            ("UserManagement_CreateEditDetailsAndDuplicateValidation", async () =>
            {
                FakeUserManagementStore store = CreateSeededUserStore();
                SessionService session = new();
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                PasswordHasher hasher = new(100_000);
                UserManagementService service = new(store, auth, hasher, new PasswordValidator());

                // Duplicate username rejected
                UserOperationResult dupUser = await service.CreateUserAsync(new CreateUserRequest
                {
                    FullName = "Duplicate User",
                    Username = "admin_one",
                    Email = "unique@medicare.example",
                    RoleId = 3,
                    Password = "Strong-Passphrase!2026",
                    ConfirmPassword = "Strong-Passphrase!2026"
                });
                AssertTrue(!dupUser.IsSuccess && dupUser.FailureReason == UserOperationFailureReason.DuplicateUsername,
                    "Duplicate username must be rejected.");

                // Duplicate email rejected
                UserOperationResult dupEmail = await service.CreateUserAsync(new CreateUserRequest
                {
                    FullName = "Duplicate Email",
                    Username = "brand_new_user",
                    Email = "admin1@medicare.example",
                    RoleId = 3,
                    Password = "Strong-Passphrase!2026",
                    ConfirmPassword = "Strong-Passphrase!2026"
                });
                AssertTrue(!dupEmail.IsSuccess && dupEmail.FailureReason == UserOperationFailureReason.DuplicateEmail,
                    "Duplicate email must be rejected.");

                // Weak password rejected
                UserOperationResult weakPass = await service.CreateUserAsync(new CreateUserRequest
                {
                    FullName = "Weak Password",
                    Username = "new_cashier_1",
                    RoleId = 3,
                    Password = "password123456",
                    ConfirmPassword = "password123456"
                });
                AssertTrue(!weakPass.IsSuccess && weakPass.FailureReason == UserOperationFailureReason.ValidationFailed,
                    "Weak password must be rejected.");

                // Successful creation with PBKDF2 hash
                UserOperationResult created = await service.CreateUserAsync(new CreateUserRequest
                {
                    FullName = "Ruwan Silva",
                    Username = "ruwan_cashier",
                    Email = "ruwan@medicare.example",
                    Phone = "077-123-4567",
                    RoleId = 3,
                    Password = "Strong-Passphrase!2026",
                    ConfirmPassword = "Strong-Passphrase!2026",
                    IsActive = true
                });
                AssertTrue(created.IsSuccess && created.User is not null, "Valid user creation must succeed.");
                string? storedHash = store.GetPasswordHash(created.User!.UserId);
                AssertTrue(!string.IsNullOrEmpty(storedHash) && hasher.VerifyPassword("Strong-Passphrase!2026", storedHash!),
                    "Created user password must be hashed with PBKDF2-SHA256.");

                // Read-only details view model exposes no password properties
                UserDetailsViewModel detailsVm = new(created.User);
                AssertTrue(detailsVm.Username == "ruwan_cashier" && detailsVm.StatusLabel == "Active", "Details VM must map safe user fields.");
                AssertTrue(typeof(UserDetailsViewModel).GetProperty("Password") is null && typeof(UserDetailsViewModel).GetProperty("PasswordHash") is null,
                    "UserDetailsViewModel must never expose password properties.");

                // Edit user updates permitted fields without touching password hash
                UserOperationResult edited = await service.UpdateUserAsync(new EditUserRequest
                {
                    UserId = created.User.UserId,
                    FullName = "Ruwan Kumara Silva",
                    Username = "ruwan_pharm",
                    Email = "ruwan.silva@medicare.example",
                    Phone = "011-987-6543",
                    RoleId = 2,
                    IsActive = true
                });
                AssertTrue(edited.IsSuccess && edited.User!.RoleName == SystemRoleNames.Pharmacist && edited.User.Username == "ruwan_pharm",
                    "Edit user must update full name, username, email, phone, and role.");
                AssertTrue(string.Equals(store.GetPasswordHash(created.User.UserId), storedHash, StringComparison.Ordinal),
                    "Edit user must never alter existing password hash.");
            }),
            ("UserManagement_PreventsSelfDeactivationSelfDemotionAndLastAdminRemoval", async () =>
            {
                FakeUserManagementStore store = CreateSeededUserStore();
                SessionService session = new();
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                UserManagementService service = new(store, auth, new PasswordHasher(100_000), new PasswordValidator());

                // Self-deactivation prevented
                UserOperationResult selfDeactivate = await service.SetUserActiveStatusAsync(1, isActive: false);
                AssertTrue(!selfDeactivate.IsSuccess && selfDeactivate.FailureReason == UserOperationFailureReason.SelfActionForbidden,
                    "Administrator must not deactivate own account.");

                // Self-demotion prevented
                UserOperationResult selfDemote = await service.UpdateUserAsync(new EditUserRequest
                {
                    UserId = 1,
                    FullName = "Admin One",
                    Username = "admin_one",
                    Email = "admin1@medicare.example",
                    RoleId = 2,
                    IsActive = true
                });
                AssertTrue(!selfDemote.IsSuccess && selfDemote.FailureReason == UserOperationFailureReason.SelfActionForbidden,
                    "Administrator must not demote own account.");

                // Deactivate second administrator (admin 2) -> allowed because admin 1 remains active
                UserOperationResult deactivateAdmin2 = await service.SetUserActiveStatusAsync(2, isActive: false);
                AssertTrue(deactivateAdmin2.IsSuccess && !deactivateAdmin2.User!.IsActive,
                    "Deactivating second administrator when another remains active should succeed.");

                // Reactivate admin 2 -> allowed
                UserOperationResult reactivateAdmin2 = await service.SetUserActiveStatusAsync(2, isActive: true);
                AssertTrue(reactivateAdmin2.IsSuccess && reactivateAdmin2.User!.IsActive,
                    "Reactivating inactive administrator should succeed.");

                // Now log in as admin 2, deactivate admin 1, then verify admin 2 cannot be deactivated/demoted by a third admin?
                // Test with admin 3 attempting to deactivate/demote admin 1 after admin 2 is deactivated:
                await service.SetUserActiveStatusAsync(2, isActive: false);
                // Switch session to a temporary external actor ID=99 (still active Admin in revalidator) to test last-admin guard on user 1
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(99, 1, SystemRoleNames.Administrator), DateTime.UtcNow);

                UserOperationResult lastAdminDeactivate = await service.SetUserActiveStatusAsync(1, isActive: false);
                AssertTrue(!lastAdminDeactivate.IsSuccess && lastAdminDeactivate.FailureReason == UserOperationFailureReason.LastAdministratorProtected,
                    "Last active Administrator must be protected from deactivation.");

                UserOperationResult lastAdminDemote = await service.UpdateUserAsync(new EditUserRequest
                {
                    UserId = 1,
                    FullName = "Admin One",
                    Username = "admin_one",
                    Email = "admin1@medicare.example",
                    RoleId = 2,
                    IsActive = true
                });
                AssertTrue(!lastAdminDemote.IsSuccess && lastAdminDemote.FailureReason == UserOperationFailureReason.LastAdministratorProtected,
                    "Last active Administrator must be protected from role demotion.");
            }),
            ("UserManagement_ConcurrentAdminUpdatesProtectLastAdministrator", async () =>
            {
                FakeUserManagementStore store = CreateSeededUserStore();
                store.SimulatedLockHoldDelay = TimeSpan.FromMilliseconds(40);
                SessionService session = new();
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(99, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                UserManagementService service = new(store, auth, new PasswordHasher(100_000), new PasswordValidator());

                // Two active administrators exist (1 and 2); run two concurrent deactivation requests
                Task<UserOperationResult> t1 = Task.Run(() => service.SetUserActiveStatusAsync(1, isActive: false));
                Task<UserOperationResult> t2 = Task.Run(() => service.SetUserActiveStatusAsync(2, isActive: false));

                UserOperationResult[] results = await Task.WhenAll(t1, t2);
                AssertTrue(results.Count(r => r.IsSuccess) == 1, "Only one of the two remaining administrators may be deactivated concurrently.");
                AssertTrue(results.Count(r => r.FailureReason == UserOperationFailureReason.LastAdministratorProtected) == 1,
                    "Second concurrent request must be blocked by LastAdministratorProtected.");
            }),
            ("UserManagement_RejectsUnauthorizedAccessAndHandlesDatabaseFailure", async () =>
            {
                FakeUserManagementStore store = CreateSeededUserStore();
                SessionService session = new();
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                UserManagementService service = new(store, auth, new PasswordHasher(100_000), new PasswordValidator());

                // Unauthenticated rejected
                UserListResult unauthList = await service.LoadUsersAsync();
                AssertTrue(!unauthList.IsSuccess && unauthList.FailureReason == UserOperationFailureReason.Unauthorized,
                    "Unauthenticated user listing must be rejected.");

                // Pharmacist rejected
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(3, 2, SystemRoleNames.Pharmacist), DateTime.UtcNow);
                UserOperationResult pharmCreate = await service.CreateUserAsync(new CreateUserRequest
                {
                    FullName = "Unauthorized",
                    Username = "unauth_u",
                    RoleId = 3,
                    Password = "Strong-Passphrase!2026",
                    ConfirmPassword = "Strong-Passphrase!2026"
                });
                AssertTrue(!pharmCreate.IsSuccess && pharmCreate.FailureReason == UserOperationFailureReason.Unauthorized,
                    "Pharmacist must not be allowed to create users.");

                // Database unavailable handled cleanly
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                store.SimulateDatabaseUnavailable = true;
                UserListResult dbFail = await service.LoadUsersAsync();
                AssertTrue(!dbFail.IsSuccess && dbFail.FailureReason == UserOperationFailureReason.DatabaseUnavailable,
                    "Database failure must return safe DatabaseUnavailable error.");
            }),
            ("UsersViewModel_RefreshesTableAndSummaryAfterCreateEditAndStatusToggle", async () =>
            {
                FakeUserManagementStore store = CreateSeededUserStore();
                SessionService session = new();
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), DateTime.UtcNow);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                UserManagementService service = new(store, auth, new PasswordHasher(100_000), new PasswordValidator());
                FakeDialogService dialogs = new() { ConfirmResult = true };
                FakeUserDialogService userDialogs = new(service);

                UsersViewModel vm = new(service, auth, dialogs, userDialogs);
                await vm.InitializeAsync();
                AssertTrue(vm.Users.Count == 4 && vm.TotalUsersCount == 4 && vm.AdministratorCount == 2,
                    "Initial load should populate 4 users and accurate summary statistics.");

                // Add user via dialog -> refreshes table & summary
                await ExecuteAsyncCommand(vm, vm.AddUserCommand);
                AssertTrue(vm.TotalUsersCount == 5 && vm.ActiveUsersCount == 4, "Adding user should refresh summary counts.");

                // Deactivate user 3 via row command -> refreshes table & summary
                User pharmacist = vm.Users.First(u => u.UserId == 3);
                await ExecuteAsyncCommand(vm, vm.DeactivateUserCommand, pharmacist);
                AssertTrue(vm.ActiveUsersCount == 3 && vm.InactiveUsersCount == 2, "Deactivating user should refresh active/inactive counts.");
            }),
            ("UserProfile_DisplaysUpdatesAndRefreshesShellHeaderWithoutRoleEscalation", async () =>
            {
                PasswordHasher hasher = new(100_000);
                FakeUserProfileStore profileStore = new();
                Role cashierRole = CreateRole(3, SystemRoleNames.Cashier, true);
                string initialHash = hasher.HashPassword("Cashier-Passphrase!2026");
                profileStore.SeedUser(CreateAuthRecord(15, cashierRole, "saman_c", initialHash, true));
                profileStore.SeedUser(CreateAuthRecord(16, cashierRole, "other_user", hasher.HashPassword("Other-Passphrase!2026"), true));

                SessionService session = new();
                User signedInCashier = CreateActiveUser(15, 3, SystemRoleNames.Cashier);
                ((ISessionInitializer)session).InitializeSession(signedInCashier, DateTime.UtcNow);

                FakeAccountStatusRevalidator revalidator = new()
                {
                    NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, signedInCashier)
                };
                AuthorizationService auth = new(session, session, revalidator);
                UserProfileService profileService = new(profileStore, session, session, auth, hasher, new PasswordValidator());

                // MainViewModel header & Profile navigation accessible for Cashier
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(auth);
                MainViewModel shell = new(nav, session, auth);
                AssertTrue(shell.OpenProfileCommand.CanExecute(null), "Cashier must be able to open My Profile.");

                UserProfileViewModel profileVm = new(profileService, auth, new FakeUserDialogService(new UserManagementService(new FakeUserManagementStore(), auth, hasher, new PasswordValidator())), new FakeDialogService());
                await profileVm.InitializeAsync();
                AssertTrue(profileVm.Username == "saman_c" && profileVm.RoleName == SystemRoleNames.Cashier, "Profile must display authenticated user.");

                // Invalid email rejected
                UserOperationResult invalidEmail = await profileService.UpdateOwnProfileAsync(new UpdateOwnProfileRequest
                {
                    FullName = "Saman Perera",
                    Email = "invalid-email",
                    Phone = "077-111-2222"
                });
                AssertTrue(!invalidEmail.IsSuccess && invalidEmail.FailureReason == UserOperationFailureReason.ValidationFailed,
                    "Invalid email must be rejected.");

                // Duplicate email rejected (belongs to user 16)
                UserOperationResult dupEmail = await profileService.UpdateOwnProfileAsync(new UpdateOwnProfileRequest
                {
                    FullName = "Saman Perera",
                    Email = "other_user@example.com",
                    Phone = "077-111-2222"
                });
                AssertTrue(!dupEmail.IsSuccess && dupEmail.FailureReason == UserOperationFailureReason.DuplicateEmail,
                    "Duplicate email belonging to another user must be rejected.");

                // Update own full name, email, phone -> refreshes session & shell header; role/status stay Cashier/Active
                UserOperationResult updated = await profileService.UpdateOwnProfileAsync(new UpdateOwnProfileRequest
                {
                    FullName = "Saman Kumara Perera",
                    Email = "saman.new@medicare.example",
                    Phone = "077-555-8899"
                });
                AssertTrue(updated.IsSuccess && updated.User is not null && updated.User.FullName == "Saman Kumara Perera", "Profile update must succeed.");
                AssertTrue(updated.User!.RoleName == SystemRoleNames.Cashier && updated.User.IsActive, "Role and status cannot be modified via profile update.");
                AssertTrue(session.FullName == "Saman Kumara Perera", "Session FullName must refresh.");
                AssertTrue(shell.CurrentUserDisplayName == "Saman Kumara Perera" && shell.CurrentUserInitials == "SP",
                    "MainViewModel header must refresh after profile update.");

                // UpdateOwnProfileRequest intentionally exposes no UserId, RoleId, or IsActive properties
                AssertTrue(typeof(UpdateOwnProfileRequest).GetProperty("UserId") is null
                    && typeof(UpdateOwnProfileRequest).GetProperty("RoleId") is null
                    && typeof(UpdateOwnProfileRequest).GetProperty("IsActive") is null,
                    "UpdateOwnProfileRequest must not allow targeting another user or modifying role/status.");
                shell.Detach();
            }),
            ("UserProfile_ChangePasswordVerifiesCurrentRejectsReuseHandlesConcurrencyAndRequiresReauth", async () =>
            {
                PasswordHasher hasher = new(100_000);
                FakeUserProfileStore profileStore = new();
                Role pharmRole = CreateRole(2, SystemRoleNames.Pharmacist, true);
                string originalHash = hasher.HashPassword("Old-Pharmacist-Pass!2026");
                profileStore.SeedUser(CreateAuthRecord(20, pharmRole, "nimali_p", originalHash, true));

                SessionService session = new();
                User pharmUser = CreateActiveUser(20, 2, SystemRoleNames.Pharmacist);
                ((ISessionInitializer)session).InitializeSession(pharmUser, DateTime.UtcNow);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator
                {
                    NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, pharmUser)
                });
                UserProfileService service = new(profileStore, session, session, auth, hasher, new PasswordValidator());

                // Wrong current password rejected
                PasswordOperationResult wrongCurrent = await service.ChangeOwnPasswordAsync(new ChangePasswordRequest
                {
                    CurrentPassword = "Wrong-Current-Password!",
                    NewPassword = "New-Pharmacist-Pass!2026",
                    ConfirmNewPassword = "New-Pharmacist-Pass!2026"
                });
                AssertTrue(!wrongCurrent.IsSuccess && wrongCurrent.FailureReason == PasswordOperationFailureReason.InvalidCurrentPassword,
                    "Wrong current password must be rejected.");

                // Weak new password rejected
                PasswordOperationResult weakNew = await service.ChangeOwnPasswordAsync(new ChangePasswordRequest
                {
                    CurrentPassword = "Old-Pharmacist-Pass!2026",
                    NewPassword = "password123456",
                    ConfirmNewPassword = "password123456"
                });
                AssertTrue(!weakNew.IsSuccess && weakNew.FailureReason == PasswordOperationFailureReason.ValidationFailed,
                    "Weak new password must be rejected.");

                // Mismatch rejected
                PasswordOperationResult mismatch = await service.ChangeOwnPasswordAsync(new ChangePasswordRequest
                {
                    CurrentPassword = "Old-Pharmacist-Pass!2026",
                    NewPassword = "New-Pharmacist-Pass!2026",
                    ConfirmNewPassword = "Mismatch-Password!2026"
                });
                AssertTrue(!mismatch.IsSuccess && mismatch.FailureReason == PasswordOperationFailureReason.ValidationFailed,
                    "Mismatched confirmation must be rejected.");

                // Password reuse rejected
                PasswordOperationResult reused = await service.ChangeOwnPasswordAsync(new ChangePasswordRequest
                {
                    CurrentPassword = "Old-Pharmacist-Pass!2026",
                    NewPassword = "Old-Pharmacist-Pass!2026",
                    ConfirmNewPassword = "Old-Pharmacist-Pass!2026"
                });
                AssertTrue(!reused.IsSuccess && reused.FailureReason == PasswordOperationFailureReason.ValidationFailed,
                    "Reusing current password must be rejected.");

                // Simulated concurrent modification (hash changed mid-flight) -> conditional update rejects stale change
                profileStore.SimulateConcurrentHashChangeBeforeUpdate = true;
                PasswordOperationResult concurrentFail = await service.ChangeOwnPasswordAsync(new ChangePasswordRequest
                {
                    CurrentPassword = "Old-Pharmacist-Pass!2026",
                    NewPassword = "New-Pharmacist-Pass!2026",
                    ConfirmNewPassword = "New-Pharmacist-Pass!2026"
                });
                AssertTrue(!concurrentFail.IsSuccess && concurrentFail.FailureReason == PasswordOperationFailureReason.ConcurrentModification,
                    "Concurrent password change must be rejected by conditional update.");
                AssertTrue(session.IsAuthenticated, "Failed concurrent update should not drop session.");

                // Successful change -> updates hash, clears session for reauthentication, new password authenticates
                profileStore.SimulateConcurrentHashChangeBeforeUpdate = false;
                PasswordOperationResult changed = await service.ChangeOwnPasswordAsync(new ChangePasswordRequest
                {
                    CurrentPassword = "Old-Pharmacist-Pass!2026",
                    NewPassword = "Fresh-Pharmacist-Pass!2026",
                    ConfirmNewPassword = "Fresh-Pharmacist-Pass!2026"
                });
                AssertTrue(changed.IsSuccess && changed.RequiresReauthentication, "Password change must succeed and require reauthentication.");
                AssertTrue(!session.IsAuthenticated && !session.HasValidSession(), "Session must be cleared after password change.");

                string newHash = profileStore.GetPasswordHash(20)!;
                AssertTrue(!string.Equals(newHash, originalHash, StringComparison.Ordinal)
                    && hasher.VerifyPassword("Fresh-Pharmacist-Pass!2026", newHash),
                    "Stored hash must verify with new password.");
            }),
            ("AdminResetPassword_RequiresAdminAuthConfirmPasswordAndUpdatesTargetLogin", async () =>
            {
                PasswordHasher hasher = new(100_000);
                FakeUserManagementStore store = CreateSeededUserStore();
                store.SetPasswordHash(1, hasher.HashPassword("Admin-Master-Pass!2026"));
                store.SetPasswordHash(3, hasher.HashPassword("Old-Pharmacist-Pass!2026"));

                SessionService session = new();
                FakeAccountStatusRevalidator revalidator = new();
                AuthorizationService auth = new(session, session, revalidator);
                UserManagementService adminService = new(store, auth, hasher, new PasswordValidator());

                // Unauthorized Pharmacist reset attempt rejected
                User pharmActor = CreateActiveUser(3, 2, SystemRoleNames.Pharmacist);
                ((ISessionInitializer)session).InitializeSession(pharmActor, DateTime.UtcNow);
                revalidator.NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, pharmActor);
                PasswordOperationResult pharmAttempt = await adminService.ResetUserPasswordAsync(new AdminResetPasswordRequest
                {
                    TargetUserId = 1,
                    TargetUsername = "admin_one",
                    AdministratorCurrentPassword = "Old-Pharmacist-Pass!2026",
                    NewPassword = "Hacked-Password!2026",
                    ConfirmNewPassword = "Hacked-Password!2026"
                });
                AssertTrue(!pharmAttempt.IsSuccess && pharmAttempt.FailureReason == PasswordOperationFailureReason.Unauthorized,
                    "Pharmacist must not be allowed to reset passwords.");

                // Switch to Administrator
                User adminActor = CreateActiveUser(1, 1, SystemRoleNames.Administrator);
                ((ISessionInitializer)session).InitializeSession(adminActor, DateTime.UtcNow);
                revalidator.NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, adminActor);

                // Wrong Administrator confirmation password rejected
                PasswordOperationResult wrongAdminPass = await adminService.ResetUserPasswordAsync(new AdminResetPasswordRequest
                {
                    TargetUserId = 3,
                    TargetUsername = "pharmacist_one",
                    AdministratorCurrentPassword = "Wrong-Admin-Password!",
                    NewPassword = "Reset-Pharmacist-Pass!2026",
                    ConfirmNewPassword = "Reset-Pharmacist-Pass!2026"
                });
                AssertTrue(!wrongAdminPass.IsSuccess && wrongAdminPass.FailureReason == PasswordOperationFailureReason.InvalidCurrentPassword,
                    "Incorrect Administrator current password must reject reset.");

                // Invalid new password rejected
                PasswordOperationResult weakTargetPass = await adminService.ResetUserPasswordAsync(new AdminResetPasswordRequest
                {
                    TargetUserId = 3,
                    TargetUsername = "pharmacist_one",
                    AdministratorCurrentPassword = "Admin-Master-Pass!2026",
                    NewPassword = "short",
                    ConfirmNewPassword = "short"
                });
                AssertTrue(!weakTargetPass.IsSuccess && weakTargetPass.FailureReason == PasswordOperationFailureReason.ValidationFailed,
                    "Weak reset password must be rejected.");

                // Self-reset rejected (Admins must use Change Password)
                PasswordOperationResult selfReset = await adminService.ResetUserPasswordAsync(new AdminResetPasswordRequest
                {
                    TargetUserId = 1,
                    TargetUsername = "admin_one",
                    AdministratorCurrentPassword = "Admin-Master-Pass!2026",
                    NewPassword = "New-Admin-Passphrase!2026",
                    ConfirmNewPassword = "New-Admin-Passphrase!2026"
                });
                AssertTrue(!selfReset.IsSuccess && selfReset.FailureReason == PasswordOperationFailureReason.SelfResetNotAllowed,
                    "Admin self-reset must direct to Change Password workflow.");

                // Successful reset for Pharmacist (user 3)
                PasswordOperationResult resetOk = await adminService.ResetUserPasswordAsync(new AdminResetPasswordRequest
                {
                    TargetUserId = 3,
                    TargetUsername = "pharmacist_one",
                    AdministratorCurrentPassword = "Admin-Master-Pass!2026",
                    NewPassword = "Reset-Pharmacist-Pass!2026",
                    ConfirmNewPassword = "Reset-Pharmacist-Pass!2026"
                });
                AssertTrue(resetOk.IsSuccess, "Authorized Administrator password reset must succeed.");
                AssertTrue(hasher.VerifyPassword("Reset-Pharmacist-Pass!2026", store.GetPasswordHash(3)!),
                    "Target user's stored hash must verify with the newly reset password.");
                AssertTrue(!hasher.VerifyPassword("Old-Pharmacist-Pass!2026", store.GetPasswordHash(3)!),
                    "Old password must no longer verify.");
            }),
            ("SettingsService_LoadsDefaultsValidatesPersistsAndHandlesCorruption", async () =>
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "MediCarePharmacy_Test_" + Guid.NewGuid().ToString("N"));
                string settingsPath = Path.Combine(tempDir, "settings.json");

                try
                {
                    SessionService session = new();
                    FakeAccountStatusRevalidator revalidator = new();
                    AuthorizationService auth = new(session, session, revalidator);
                    SettingsService settingsService = new(settingsPath, auth);

                    // 1. Missing file loads defaults cleanly
                    SettingsLoadResult missingLoad = await settingsService.LoadAsync();
                    AssertTrue(!missingLoad.LoadedFromFile && !missingLoad.RecoveredFromCorruption, "Missing file should load defaults cleanly.");
                    AssertTrue(missingLoad.Settings.InactivityTimeoutMinutes == 15 && missingLoad.Settings.DateFormat == SupportedDateFormats.IsoDate,
                        "Default timeout (15 min) and date format should apply.");

                    // 2. Non-admin cannot save settings
                    User cashier = CreateActiveUser(3, 3, SystemRoleNames.Cashier);
                    ((ISessionInitializer)session).InitializeSession(cashier, DateTime.UtcNow);
                    revalidator.NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, cashier);
                    SettingsSaveResult deniedSave = await settingsService.SaveSettingsAsync(ApplicationSettings.CreateDefault());
                    AssertTrue(!deniedSave.IsSuccess, "Cashier must not be allowed to modify application settings.");

                    // 3. Switch to Admin; invalid settings are rejected
                    User admin = CreateActiveUser(1, 1, SystemRoleNames.Administrator);
                    ((ISessionInitializer)session).InitializeSession(admin, DateTime.UtcNow);
                    revalidator.NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, admin);

                    SettingsSaveResult invalidSave = await settingsService.SaveSettingsAsync(new ApplicationSettings
                    {
                        DateFormat = "invalid-format",
                        DefaultExportDirectory = "relative/path",
                        PharmacyName = "",
                        PharmacyEmail = "bad-email",
                        InactivityTimeoutMinutes = 99
                    });
                    AssertTrue(!invalidSave.IsSuccess && invalidSave.FieldErrors.Count >= 4, "Invalid settings must fail validation.");

                    // 4. Valid settings save and persist across a fresh SettingsService instance (simulated restart)
                    string customExportDir = Path.Combine(tempDir, "ReportsOut");
                    SettingsSaveResult validSave = await settingsService.SaveSettingsAsync(new ApplicationSettings
                    {
                        DateFormat = SupportedDateFormats.DayMonthYearSlash,
                        DefaultExportDirectory = customExportDir,
                        ShowDashboardOperationalTips = false,
                        PharmacyName = "MediCare Central Branch",
                        PharmacyAddress = "120 Galle Rd, Colombo",
                        PharmacyPhone = "011-234-5678",
                        PharmacyEmail = "desk@medicare.example",
                        InactivityTimeoutMinutes = 20
                    });
                    AssertTrue(validSave.IsSuccess, "Valid settings should save.");
                    string rawJson = await File.ReadAllTextAsync(settingsPath);
                    AssertTrue(!rawJson.Contains("password", StringComparison.OrdinalIgnoreCase), "Settings file must never store credentials.");

                    SettingsService restartedService = new(settingsPath, auth);
                    SettingsLoadResult reloaded = await restartedService.LoadAsync();
                    AssertTrue(reloaded.LoadedFromFile && reloaded.Settings.PharmacyName == "MediCare Central Branch",
                        "Saved pharmacy name must persist after restart.");
                    AssertTrue(reloaded.Settings.InactivityTimeoutMinutes == 20 && reloaded.Settings.DateFormat == SupportedDateFormats.DayMonthYearSlash,
                        "Saved timeout and date format must persist after restart.");

                    // 5. Corrupted JSON recovers defaults safely
                    await File.WriteAllTextAsync(settingsPath, "{ invalid json !!!");
                    SettingsLoadResult corruptLoad = await restartedService.LoadAsync();
                    AssertTrue(corruptLoad.RecoveredFromCorruption && corruptLoad.Settings.InactivityTimeoutMinutes == 15,
                        "Corrupted JSON must recover safely to defaults.");

                    // 6. Tampered JSON containing password property is rejected safely
                    await File.WriteAllTextAsync(settingsPath, "{\"password\":\"secret123\"}");
                    SettingsLoadResult secretTamperLoad = await restartedService.LoadAsync();
                    AssertTrue(secretTamperLoad.RecoveredFromCorruption, "Settings containing credential keys must be rejected safely.");
                }
                finally
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, recursive: true);
                    }
                }
            }),
            ("SettingsViewModel_ExposesNonSensitiveDiagnosticsAndTracksUnsavedChanges", async () =>
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "MediCarePharmacy_VmTest_" + Guid.NewGuid().ToString("N"));
                string settingsPath = Path.Combine(tempDir, "settings.json");

                try
                {
                    SessionService session = new();
                    User admin = CreateActiveUser(1, 1, SystemRoleNames.Administrator);
                    ((ISessionInitializer)session).InitializeSession(admin, DateTime.UtcNow);
                    AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator
                    {
                        NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, admin)
                    });
                    SettingsService settingsService = new(settingsPath, auth);
                    SettingsViewModel vm = new(
                        settingsService,
                        session,
                        auth,
                        new FakeUserDialogService(new UserManagementService(new FakeUserManagementStore(), auth, new PasswordHasher(100_000), new PasswordValidator())),
                        new FakeDialogService(),
                        new MediCarePharmacy.Data.DatabaseConnection());

                    AssertTrue(vm.FixedCurrencyDisplay.StartsWith("LKR", StringComparison.Ordinal), "Currency must stay fixed to LKR.");
                    AssertTrue(!string.IsNullOrWhiteSpace(vm.ApplicationVersion), "Version must be populated from assembly metadata.");
                    AssertTrue(!vm.DatabasePasswordSourceSummary.Contains("Password=", StringComparison.OrdinalIgnoreCase),
                        "Database diagnostics must not display full connection strings or secrets.");
                    AssertTrue(!vm.HasUnsavedChanges, "Initial SettingsViewModel should not be dirty.");

                    vm.PharmacyName = "Updated Pharmacy Name";
                    AssertTrue(vm.HasUnsavedChanges, "Editing PharmacyName must flag HasUnsavedChanges.");
                    vm.DiscardUnsavedChanges();
                    AssertTrue(!vm.HasUnsavedChanges, "DiscardUnsavedChanges must restore clean state.");

                    await settingsService.LoadAsync();
                }
                finally
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, recursive: true);
                    }
                }
            }),
            ("SessionInactivityMonitor_TracksActivityShowsWarningDefersTransactionsAndExpires", () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero));
                SessionService session = new(time);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                SettingsService settingsService = new(Path.Combine(Path.GetTempPath(), "unused_" + Guid.NewGuid().ToString("N") + ".json"), auth);
                PendingOperationTracker opTracker = new();

                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(5, 2, SystemRoleNames.Pharmacist), time.GetUtcNow().UtcDateTime);

                // Use a 5-minute timeout + 60s warning window with FakeTimeProvider (no waiting required).
                using SessionInactivityMonitor monitor = new(
                    session,
                    settingsService,
                    opTracker,
                    warningWindow: TimeSpan.FromSeconds(60),
                    timeoutOverride: TimeSpan.FromMinutes(5));

                int warnings = 0;
                int expirations = 0;
                monitor.InactivityWarningTriggered += (_, _) => warnings++;
                monitor.SessionExpiredDueToInactivity += (_, _) => expirations++;

                // Background evaluation without user activity does NOT reset LastActivityAtUtc
                DateTime initialActivity = session.LastActivityAtUtc!.Value;
                time.Advance(TimeSpan.FromMinutes(2));
                monitor.Evaluate();
                AssertTrue(session.LastActivityAtUtc == initialActivity, "Background monitor tick must not reset LastActivityAtUtc.");
                AssertTrue(warnings == 0 && expirations == 0, "Should not warn before warning window.");

                // Genuine user activity resets inactivity timer
                monitor.RecordUserActivity();
                AssertTrue(session.LastActivityAtUtc > initialActivity, "Genuine activity must update LastActivityAtUtc.");

                // Advance 4m15s -> enters 60s warning window
                time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(15));
                monitor.Evaluate();
                AssertTrue(warnings == 1 && monitor.IsWarningActive && session.HasValidSession(), "Warning should trigger before expiry.");

                // Advance past 5m while an active DB transaction is running -> expiration must be deferred
                using (IDisposable txOp = opTracker.BeginOperation("POS Sale"))
                {
                    time.Advance(TimeSpan.FromMinutes(1));
                    monitor.Evaluate();
                    AssertTrue(session.HasValidSession() && expirations == 0,
                        "Active database operation must defer automatic session expiration.");
                }

                // Once transaction completes, next evaluation expires session
                monitor.Evaluate();
                AssertTrue(expirations == 1 && session.IsExpired && !session.HasValidSession(),
                    "Session must expire after timeout once active transaction ends.");
                AssertTrue(!auth.IsAuthenticated() && !auth.HasPermission(Permission.ProcessSales),
                    "Expired session must be blocked from protected operations.");
                return Task.CompletedTask;
            }),
            ("LogoutService_ChecksUnsavedChangesClearsSessionAndIsolatesNextUser", async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 16, 0, 0, TimeSpan.Zero));
                SessionService session = new(time);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                FakeDialogService dialogs = new() { ConfirmResult = false };
                PendingOperationTracker opTracker = new();
                LogoutService logoutService = new(session, dialogs, opTracker);

                // Sign in as User 1 (Administrator)
                ((ISessionInitializer)session).InitializeSession(new User
                {
                    UserId = 1,
                    RoleId = 1,
                    RoleName = SystemRoleNames.Administrator,
                    IsRoleActive = true,
                    Username = "admin_first",
                    FullName = "First Admin",
                    IsActive = true
                }, time.GetUtcNow().UtcDateTime);

                INavigationService nav1 = NavigationBootstrapper.CreateConfiguredNavigationService(auth);
                MainViewModel shell1 = new(nav1, session, auth, dialogs, logoutService);
                AssertTrue(shell1.CurrentUserDisplayName == "First Admin", "Shell 1 should display First Admin.");

                // Cancelled logout preserves session
                bool cancelled = await logoutService.LogoutAsync(nav1);
                AssertTrue(!cancelled && session.HasValidSession() && nav1.CurrentViewModel is not null,
                    "Cancelled logout must retain active session and view.");

                // Confirmed logout clears session and navigation
                dialogs.ConfirmResult = true;
                bool loggedOut = await logoutService.LogoutAsync(nav1);
                AssertTrue(loggedOut && !session.HasValidSession() && session.LastEndReason == SessionEndReason.UserLogout,
                    "Confirmed logout must clear session with UserLogout reason.");
                AssertTrue(nav1.CurrentViewModel is null && shell1.NavigationItems.Count == 0,
                    "Logout must clear current view and sidebar destinations.");
                shell1.Detach();

                // Second user signs in -> fresh shell & isolated identity
                ((ISessionInitializer)session).InitializeSession(new User
                {
                    UserId = 22,
                    RoleId = 3,
                    RoleName = SystemRoleNames.Cashier,
                    IsRoleActive = true,
                    Username = "cashier_second",
                    FullName = "Second Cashier",
                    IsActive = true
                }, time.GetUtcNow().UtcDateTime);

                INavigationService nav2 = NavigationBootstrapper.CreateConfiguredNavigationService(auth);
                MainViewModel shell2 = new(nav2, session, auth, dialogs, logoutService);
                AssertTrue(shell2.CurrentUserDisplayName == "Second Cashier" && shell2.CurrentUserRole == "Cashier (@cashier_second)",
                    "Fresh shell must show second user.");
                AssertTrue(!nav2.CanNavigateTo(NavigationKey.Users) && !nav2.CanNavigateTo(NavigationKey.Settings),
                    "Second Cashier must not retain previous Administrator's routes.");

                // Verify multiple login/logout cycles work cleanly without duplicate handlers
                bool loggedOut2 = await logoutService.LogoutAsync(nav2);
                AssertTrue(loggedOut2 && !session.HasValidSession(), "Second logout must succeed cleanly.");
                shell2.Detach();
            }),
            ("LogoutService_DetectsUnsavedChangesAndPendingOperations", async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 17, 0, 0, TimeSpan.Zero));
                SessionService session = new(time);
                AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator());
                FakeDialogService dialogs = new() { ConfirmResult = false };
                PendingOperationTracker opTracker = new();
                LogoutService logoutService = new(session, dialogs, opTracker);

                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), time.GetUtcNow().UtcDateTime);

                NavigationService nav = new(auth);
                FakeUnsavedViewModel unsavedVm = new();
                nav.Register(NavigationKey.Dashboard, () => unsavedVm);
                nav.NavigateTo(NavigationKey.Dashboard);

                // Cancelled logout preserves unsaved edits
                bool cancelledUnsaved = await logoutService.LogoutAsync(nav);
                AssertTrue(!cancelledUnsaved && unsavedVm.HasUnsavedChanges && session.HasValidSession(),
                    "Declining logout must preserve unsaved changes and active session.");

                // Confirmed logout discards unsaved edits and clears session
                dialogs.ConfirmResult = true;
                bool confirmedUnsaved = await logoutService.LogoutAsync(nav);
                AssertTrue(confirmedUnsaved && !unsavedVm.HasUnsavedChanges && !session.HasValidSession(),
                    "Confirmed logout must invoke DiscardUnsavedChanges and clear session.");

                // Active pending operation that finishes before wait timeout allows safe logout
                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(1, 1, SystemRoleNames.Administrator), time.GetUtcNow().UtcDateTime);
                IDisposable pendingOp = opTracker.BeginOperation("Stock Adjustment");
                _ = Task.Run(async () =>
                {
                    await Task.Delay(120).ConfigureAwait(false);
                    pendingOp.Dispose();
                });

                bool loggedOutAfterOp = await logoutService.LogoutAsync(nav);
                AssertTrue(loggedOutAfterOp && !opTracker.HasActiveOperations && !session.HasValidSession(),
                    "Logout should wait for completing pending operation and sign out cleanly.");
            }),
            ("SessionService_And_SettingsResetToDefaults_EdgeCases", async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 18, 0, 0, TimeSpan.Zero));
                SessionService session = new(time);
                TimeSpan timeout = TimeSpan.FromMinutes(10);

                // Unauthenticated session returns null remaining time and not expired
                AssertTrue(session.GetRemainingTime(timeout) is null && !session.IsSessionExpired(timeout),
                    "Unauthenticated session should not report remaining time.");

                ((ISessionInitializer)session).InitializeSession(CreateActiveUser(4, 2, SystemRoleNames.Pharmacist), time.GetUtcNow().UtcDateTime);
                AssertTrue(session.GetRemainingTime(timeout) == TimeSpan.FromMinutes(10), "Initial remaining time must equal full timeout.");

                time.Advance(TimeSpan.FromMinutes(6));
                AssertTrue(session.GetRemainingTime(timeout) == TimeSpan.FromMinutes(4) && !session.IsSessionExpired(timeout),
                    "Remaining time should decrease accurately.");

                time.Advance(TimeSpan.FromMinutes(4));
                AssertTrue(session.IsSessionExpired(timeout) && session.GetRemainingTime(timeout) == TimeSpan.Zero,
                    "Session should report expired once elapsed reaches timeout.");

                // ResetToDefaultsAsync restores defaults on disk
                string tempDir = Path.Combine(Path.GetTempPath(), "MediCarePharmacy_ResetTest_" + Guid.NewGuid().ToString("N"));
                string settingsPath = Path.Combine(tempDir, "settings.json");
                try
                {
                    User admin = CreateActiveUser(1, 1, SystemRoleNames.Administrator);
                    ((ISessionInitializer)session).InitializeSession(admin, time.GetUtcNow().UtcDateTime);
                    AuthorizationService auth = new(session, session, new FakeAccountStatusRevalidator
                    {
                        NextResult = new AccountRevalidationResult(AccountRevalidationOutcome.Valid, admin)
                    });
                    SettingsService settingsService = new(settingsPath, auth);
                    await settingsService.SaveSettingsAsync(new ApplicationSettings
                    {
                        DateFormat = SupportedDateFormats.DayMonthNameYear,
                        DefaultExportDirectory = Path.Combine(tempDir, "Exports"),
                        PharmacyName = "Temp Pharmacy",
                        InactivityTimeoutMinutes = 30
                    });

                    SettingsSaveResult resetResult = await settingsService.ResetToDefaultsAsync();
                    AssertTrue(resetResult.IsSuccess && resetResult.SavedSettings!.InactivityTimeoutMinutes == 15 && resetResult.SavedSettings.PharmacyName == "MediCarePharmacy",
                        "ResetToDefaultsAsync must restore default settings.");
                }
                finally
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, recursive: true);
                    }
                }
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

        public Task<UserAuthRecord?> GetAuthRecordByIdForUpdateAsync(MySqlConnection connection, MySqlTransaction? transaction, uint userId, CancellationToken cancellationToken = default)
        {
            _byId.TryGetValue(userId, out UserAuthRecord? record);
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

        public Task<bool> UpdatePasswordHashIfMatchesAsync(MySqlConnection connection, MySqlTransaction? transaction, uint userId, string expectedCurrentHash, string newPasswordHash, CancellationToken cancellationToken = default)
        {
            if (!_byId.TryGetValue(userId, out UserAuthRecord? existing)
                || !string.Equals(existing.PasswordHash, expectedCurrentHash, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            return UpdatePasswordHashAsync(userId, newPasswordHash, cancellationToken);
        }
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

        public Task<Role?> GetByIdForUpdateAsync(MySqlConnection connection, MySqlTransaction? transaction, uint roleId, CancellationToken cancellationToken = default) =>
            GetByIdAsync(roleId, cancellationToken);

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

    private static async Task ExecuteAsyncCommand(
        BaseViewModel viewModel,
        System.Windows.Input.ICommand command,
        object? parameter = null)
    {
        command.Execute(parameter);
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

        public bool IsExpired => false;

        public AuthenticatedSession? CurrentSession => null;

        public uint? UserId => _user.UserId;

        public string? Username => _user.Username;

        public string? FullName => _user.FullName;

        public uint? RoleId => _user.RoleId;

        public string? RoleName => _user.RoleName;

        public DateTime? AuthenticatedAtUtc => DateTime.UtcNow;

        public DateTime? LastActivityAtUtc => DateTime.UtcNow;

        public SessionEndReason LastEndReason => SessionEndReason.None;

        public event EventHandler? SessionChanged { add { } remove { } }

        public User? GetCurrentUser() => _user;

        public bool HasValidSession() => true;

        public void RecordActivity() { }

        public bool IsSessionExpired(TimeSpan inactivityTimeout) => false;

        public TimeSpan? GetRemainingTime(TimeSpan inactivityTimeout) => inactivityTimeout;

        public void ExpireSession() { }

        public void ClearSession() { }

        public void ClearSession(SessionEndReason reason) { }
    }

    private sealed class FakeUnsavedViewModel : BaseViewModel, IUnsavedChangesAware
    {
        public bool HasUnsavedChanges { get; private set; } = true;

        public string? UnsavedChangesDescription => "Pending Form Edits";

        public void DiscardUnsavedChanges() => HasUnsavedChanges = false;
    }

    private sealed class FakeDialogService : IDialogService
    {
        public int AccessDeniedCallCount { get; private set; }

        public bool ConfirmResult { get; set; }

        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) =>
            ConfirmResult;

        public void ShowAccessDenied(string? message = null) => AccessDeniedCallCount++;
    }

    private static FakeUserManagementStore CreateSeededUserStore()
    {
        FakeUserManagementStore store = new();
        Role adminRole = CreateRole(1, SystemRoleNames.Administrator, true);
        Role pharmRole = CreateRole(2, SystemRoleNames.Pharmacist, true);
        Role cashRole = CreateRole(3, SystemRoleNames.Cashier, true);
        store.SeedRole(adminRole);
        store.SeedRole(pharmRole);
        store.SeedRole(cashRole);

        store.SeedUser(1, adminRole, "admin_one", "Admin One", "admin1@medicare.example", "011-111-1111", true);
        store.SeedUser(2, adminRole, "admin_two", "Admin Two", "admin2@medicare.example", "011-222-2222", true);
        store.SeedUser(3, pharmRole, "pharmacist_one", "Pharmacist One", "pharm1@medicare.example", "011-333-3333", true);
        store.SeedUser(4, cashRole, "cashier_inactive", "Cashier Inactive", "cash4@medicare.example", "011-444-4444", false);
        return store;
    }

    private sealed class FakeUserDialogService : IUserDialogService
    {
        private readonly IUserManagementService _service;

        public FakeUserDialogService(IUserManagementService service)
        {
            _service = service;
        }

        public User? ShowAddUserDialog(IReadOnlyList<Role> activeRoles)
        {
            UserOperationResult created = _service.CreateUserAsync(new CreateUserRequest
            {
                FullName = "Dialog Created Cashier",
                Username = "dialog_cashier",
                Email = "dialog.cashier@medicare.example",
                RoleId = activeRoles.First(r => r.RoleName == SystemRoleNames.Cashier).RoleId,
                Password = "Dialog-Passphrase!2026",
                ConfirmPassword = "Dialog-Passphrase!2026",
                IsActive = true
            }).GetAwaiter().GetResult();
            return created.User;
        }

        public User? ShowEditUserDialog(User user, IReadOnlyList<Role> activeRoles) => user;

        public void ShowUserDetailsDialog(User user) { }

        public bool ShowResetPasswordDialog(User targetUser) => true;

        public bool ShowChangePasswordDialog() => true;
    }

    private sealed class FakeUserManagementStore : IUserManagementStore
    {
        private readonly SemaphoreSlim _txLock = new(1, 1);
        private readonly Dictionary<uint, Role> _roles = [];
        private readonly Dictionary<uint, UserAuthRecord> _users = [];
        private uint _nextId = 10;

        public bool SimulateDatabaseUnavailable { get; set; }

        public TimeSpan SimulatedLockHoldDelay { get; set; } = TimeSpan.Zero;

        public void SeedRole(Role role) => _roles[role.RoleId] = role;

        public void SeedUser(uint id, Role role, string username, string fullName, string email, string phone, bool isActive)
        {
            _users[id] = new UserAuthRecord
            {
                UserId = id,
                RoleId = role.RoleId,
                RoleName = role.RoleName,
                IsRoleActive = role.IsActive,
                Username = username,
                PasswordHash = "PBKDF2-SHA256$v1$100000$AAAA$BBBB",
                FullName = fullName,
                Email = email,
                Phone = phone,
                IsActive = isActive,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
        }

        public string? GetPasswordHash(uint userId) =>
            _users.TryGetValue(userId, out UserAuthRecord? record) ? record.PasswordHash : null;

        public void SetPasswordHash(uint userId, string passwordHash)
        {
            if (_users.TryGetValue(userId, out UserAuthRecord? existing))
            {
                _users[userId] = new UserAuthRecord
                {
                    UserId = existing.UserId,
                    RoleId = existing.RoleId,
                    RoleName = existing.RoleName,
                    IsRoleActive = existing.IsRoleActive,
                    Username = existing.Username,
                    PasswordHash = passwordHash,
                    FullName = existing.FullName,
                    Email = existing.Email,
                    Phone = existing.Phone,
                    IsActive = existing.IsActive,
                    LastLoginAt = existing.LastLoginAt,
                    CreatedAt = existing.CreatedAt,
                    UpdatedAt = existing.UpdatedAt
                };
            }
        }

        public Task<IReadOnlyList<User>> SearchUsersAsync(UserSearchFilter filter, CancellationToken cancellationToken = default)
        {
            if (SimulateDatabaseUnavailable)
            {
                throw new InvalidOperationException("Simulated MySQL connectivity failure.");
            }

            IEnumerable<User> query = _users.Values.Select(u => u.ToSafeUser());
            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                string term = filter.SearchText.Trim();
                query = query.Where(u =>
                    u.Username.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || u.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (u.Email?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (u.Phone?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            if (filter.RoleId.HasValue)
            {
                query = query.Where(u => u.RoleId == filter.RoleId.Value);
            }

            if (filter.IsActive.HasValue)
            {
                query = query.Where(u => u.IsActive == filter.IsActive.Value);
            }

            return Task.FromResult<IReadOnlyList<User>>(query.OrderBy(u => u.FullName).ToList());
        }

        public Task<IReadOnlyList<Role>> GetActiveRolesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Role>>(_roles.Values.Where(r => r.IsActive).ToList());

        public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_users.TryGetValue(userId, out UserAuthRecord? record) ? record.ToSafeUser() : null);

        public async Task<UserOperationResult> ExecuteAtomicOperationAsync(
            Func<IUserManagementTransactionScope, Task<UserOperationResult>> work,
            CancellationToken cancellationToken = default)
        {
            if (SimulateDatabaseUnavailable)
            {
                return UserOperationResult.Failed(UserOperationFailureReason.DatabaseUnavailable, "Simulated database unavailable.");
            }

            await _txLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (SimulatedLockHoldDelay > TimeSpan.Zero)
                {
                    await Task.Delay(SimulatedLockHoldDelay, cancellationToken).ConfigureAwait(false);
                }

                await using FakeTxScope scope = new(this);
                return await work(scope).ConfigureAwait(false);
            }
            finally
            {
                _txLock.Release();
            }
        }

        public async Task<PasswordOperationResult> ExecutePasswordResetOperationAsync(
            Func<IUserManagementTransactionScope, Task<PasswordOperationResult>> work,
            CancellationToken cancellationToken = default)
        {
            if (SimulateDatabaseUnavailable)
            {
                return PasswordOperationResult.Failed(PasswordOperationFailureReason.DatabaseUnavailable, "Simulated database unavailable.");
            }

            await _txLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await using FakeTxScope scope = new(this);
                return await work(scope).ConfigureAwait(false);
            }
            finally
            {
                _txLock.Release();
            }
        }

        private sealed class FakeTxScope : IUserManagementTransactionScope
        {
            private readonly FakeUserManagementStore _owner;
            private readonly Dictionary<uint, UserAuthRecord> _workingUsers;

            public FakeTxScope(FakeUserManagementStore owner)
            {
                _owner = owner;
                _workingUsers = new Dictionary<uint, UserAuthRecord>(owner._users);
            }

            public Task<IReadOnlyList<uint>> LockActiveAdministratorIdsAsync(CancellationToken cancellationToken = default)
            {
                List<uint> ids = _workingUsers.Values
                    .Where(u => u.IsActive && u.IsRoleActive && u.RoleName == SystemRoleNames.Administrator)
                    .Select(u => u.UserId)
                    .ToList();
                return Task.FromResult<IReadOnlyList<uint>>(ids);
            }

            public Task<User?> LockUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
                GetUserByIdAsync(userId, cancellationToken);

            public Task<Role?> LockRoleByIdAsync(uint roleId, CancellationToken cancellationToken = default) =>
                Task.FromResult(_owner._roles.TryGetValue(roleId, out Role? role) ? role : null);

            public Task<bool> UsernameExistsAsync(string username, uint? excludeUserId = null, CancellationToken cancellationToken = default) =>
                Task.FromResult(_workingUsers.Values.Any(u =>
                    string.Equals(u.Username, username.Trim(), StringComparison.OrdinalIgnoreCase)
                    && (!excludeUserId.HasValue || u.UserId != excludeUserId.Value)));

            public Task<bool> EmailExistsAsync(string email, uint? excludeUserId = null, CancellationToken cancellationToken = default) =>
                Task.FromResult(_workingUsers.Values.Any(u =>
                    u.Email is not null
                    && string.Equals(u.Email, email.Trim(), StringComparison.OrdinalIgnoreCase)
                    && (!excludeUserId.HasValue || u.UserId != excludeUserId.Value)));

            public Task<uint> CreateUserAsync(NewUserRecord record, CancellationToken cancellationToken = default)
            {
                uint id = _owner._nextId++;
                Role role = _owner._roles[record.RoleId];
                _workingUsers[id] = new UserAuthRecord
                {
                    UserId = id,
                    RoleId = role.RoleId,
                    RoleName = role.RoleName,
                    IsRoleActive = role.IsActive,
                    Username = record.Username,
                    PasswordHash = record.PasswordHash,
                    FullName = record.FullName,
                    Email = record.Email,
                    Phone = record.Phone,
                    IsActive = record.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                return Task.FromResult(id);
            }

            public Task<bool> UpdateUserDetailsAsync(UpdateUserDetailsRequest request, CancellationToken cancellationToken = default)
            {
                if (!_workingUsers.TryGetValue(request.UserId, out UserAuthRecord? existing))
                {
                    return Task.FromResult(false);
                }

                Role role = _owner._roles[request.RoleId];
                _workingUsers[request.UserId] = new UserAuthRecord
                {
                    UserId = existing.UserId,
                    RoleId = role.RoleId,
                    RoleName = role.RoleName,
                    IsRoleActive = role.IsActive,
                    Username = request.Username,
                    PasswordHash = existing.PasswordHash,
                    FullName = request.FullName,
                    Email = request.Email,
                    Phone = request.Phone,
                    IsActive = request.IsActive,
                    LastLoginAt = existing.LastLoginAt,
                    CreatedAt = existing.CreatedAt,
                    UpdatedAt = DateTime.UtcNow
                };
                return Task.FromResult(true);
            }

            public Task<bool> SetActiveStatusAsync(uint userId, bool isActive, CancellationToken cancellationToken = default)
            {
                if (!_workingUsers.TryGetValue(userId, out UserAuthRecord? existing))
                {
                    return Task.FromResult(false);
                }

                _workingUsers[userId] = new UserAuthRecord
                {
                    UserId = existing.UserId,
                    RoleId = existing.RoleId,
                    RoleName = existing.RoleName,
                    IsRoleActive = existing.IsRoleActive,
                    Username = existing.Username,
                    PasswordHash = existing.PasswordHash,
                    FullName = existing.FullName,
                    Email = existing.Email,
                    Phone = existing.Phone,
                    IsActive = isActive,
                    LastLoginAt = existing.LastLoginAt,
                    CreatedAt = existing.CreatedAt,
                    UpdatedAt = DateTime.UtcNow
                };
                return Task.FromResult(true);
            }

            public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
                Task.FromResult(_workingUsers.TryGetValue(userId, out UserAuthRecord? record) ? record.ToSafeUser() : null);

            public Task<UserAuthRecord?> LockAuthRecordByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
                Task.FromResult(_workingUsers.TryGetValue(userId, out UserAuthRecord? record) ? record : null);

            public Task<bool> UpdatePasswordHashIfMatchesAsync(
                uint userId,
                string expectedCurrentHash,
                string newPasswordHash,
                CancellationToken cancellationToken = default)
            {
                if (!_workingUsers.TryGetValue(userId, out UserAuthRecord? existing)
                    || !string.Equals(existing.PasswordHash, expectedCurrentHash, StringComparison.Ordinal))
                {
                    return Task.FromResult(false);
                }

                _workingUsers[userId] = new UserAuthRecord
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
                    UpdatedAt = DateTime.UtcNow
                };
                return Task.FromResult(true);
            }

            public Task CommitAsync(CancellationToken cancellationToken = default)
            {
                _owner._users.Clear();
                foreach (KeyValuePair<uint, UserAuthRecord> kvp in _workingUsers)
                {
                    _owner._users[kvp.Key] = kvp.Value;
                }

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class FakeUserProfileStore : IUserProfileStore
    {
        private readonly Dictionary<uint, UserAuthRecord> _users = [];

        public bool SimulateConcurrentHashChangeBeforeUpdate { get; set; }

        public void SeedUser(UserAuthRecord record) => _users[record.UserId] = record;

        public string? GetPasswordHash(uint userId) =>
            _users.TryGetValue(userId, out UserAuthRecord? record) ? record.PasswordHash : null;

        public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_users.TryGetValue(userId, out UserAuthRecord? record) ? record.ToSafeUser() : null);

        public Task<UserOperationResult> ExecuteProfileTransactionAsync(
            Func<IUserProfileTransactionScope, Task<UserOperationResult>> work,
            CancellationToken cancellationToken = default) =>
            work(new Scope(this));

        public Task<PasswordOperationResult> ExecutePasswordTransactionAsync(
            Func<IUserProfileTransactionScope, Task<PasswordOperationResult>> work,
            CancellationToken cancellationToken = default) =>
            work(new Scope(this));

        private sealed class Scope : IUserProfileTransactionScope
        {
            private readonly FakeUserProfileStore _owner;
            private readonly Dictionary<uint, UserAuthRecord> _working;

            public Scope(FakeUserProfileStore owner)
            {
                _owner = owner;
                _working = new Dictionary<uint, UserAuthRecord>(owner._users);
            }

            public Task<User?> LockUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
                GetUserByIdAsync(userId, cancellationToken);

            public Task<UserAuthRecord?> LockAuthRecordByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
                Task.FromResult(_working.TryGetValue(userId, out UserAuthRecord? record) ? record : null);

            public Task<bool> EmailExistsAsync(string email, uint excludeUserId, CancellationToken cancellationToken = default) =>
                Task.FromResult(_working.Values.Any(u =>
                    u.Email is not null
                    && string.Equals(u.Email, email.Trim(), StringComparison.OrdinalIgnoreCase)
                    && u.UserId != excludeUserId));

            public Task<bool> UpdateOwnProfileAsync(uint userId, string fullName, string? email, string? phone, CancellationToken cancellationToken = default)
            {
                if (!_working.TryGetValue(userId, out UserAuthRecord? existing))
                {
                    return Task.FromResult(false);
                }

                _working[userId] = new UserAuthRecord
                {
                    UserId = existing.UserId,
                    RoleId = existing.RoleId,
                    RoleName = existing.RoleName,
                    IsRoleActive = existing.IsRoleActive,
                    Username = existing.Username,
                    PasswordHash = existing.PasswordHash,
                    FullName = fullName.Trim(),
                    Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
                    Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
                    IsActive = existing.IsActive,
                    LastLoginAt = existing.LastLoginAt,
                    CreatedAt = existing.CreatedAt,
                    UpdatedAt = DateTime.UtcNow
                };
                return Task.FromResult(true);
            }

            public Task<bool> UpdatePasswordHashIfMatchesAsync(uint userId, string expectedCurrentHash, string newPasswordHash, CancellationToken cancellationToken = default)
            {
                if (_owner.SimulateConcurrentHashChangeBeforeUpdate)
                {
                    return Task.FromResult(false);
                }

                if (!_working.TryGetValue(userId, out UserAuthRecord? existing)
                    || !string.Equals(existing.PasswordHash, expectedCurrentHash, StringComparison.Ordinal))
                {
                    return Task.FromResult(false);
                }

                _working[userId] = new UserAuthRecord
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
                    UpdatedAt = DateTime.UtcNow
                };
                return Task.FromResult(true);
            }

            public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
                Task.FromResult(_working.TryGetValue(userId, out UserAuthRecord? record) ? record.ToSafeUser() : null);

            public Task CommitAsync(CancellationToken cancellationToken = default)
            {
                _owner._users.Clear();
                foreach (KeyValuePair<uint, UserAuthRecord> kvp in _working)
                {
                    _owner._users[kvp.Key] = kvp.Value;
                }

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
