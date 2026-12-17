using System.Reflection;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;
using MediCarePharmacy.Services.Auth;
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
}
