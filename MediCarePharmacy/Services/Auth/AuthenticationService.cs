using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Coordinates asynchronous credential verification, active-account/role checks,
/// password hash upgrades, login timestamp updates, throttling, and session initialization.
/// </summary>
public sealed class AuthenticationService : IAuthenticationService
{
    private const string GenericInvalidCredentialsMessage = "Invalid username or password.";

    // Precomputed dummy PBKDF2 hash used when username is not found to equalize timing.
    private static readonly Lazy<string> DummyPasswordHash =
        new(() => new PasswordHasher(PasswordHasher.DefaultIterations).HashPassword("DummyTimingEqualization!2026"));

    private readonly IAuthRepository _authRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ISessionInitializer _sessionInitializer;
    private readonly LoginAttemptThrottler _throttler;
    private readonly TimeProvider _timeProvider;

    public AuthenticationService()
        : this(new DatabaseConnection())
    {
    }

    public AuthenticationService(DatabaseConnection databaseConnection)
        : this(
            new AuthRepository(databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection))),
            new RoleRepository(databaseConnection),
            new PasswordHasher(),
            SessionService.Shared,
            new LoginAttemptThrottler(),
            TimeProvider.System)
    {
    }

    internal AuthenticationService(
        IAuthRepository authRepository,
        IRoleRepository roleRepository,
        IPasswordHasher passwordHasher,
        ISessionInitializer sessionInitializer,
        LoginAttemptThrottler? throttler = null,
        TimeProvider? timeProvider = null)
    {
        _authRepository = authRepository ?? throw new ArgumentNullException(nameof(authRepository));
        _roleRepository = roleRepository ?? throw new ArgumentNullException(nameof(roleRepository));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _sessionInitializer = sessionInitializer ?? throw new ArgumentNullException(nameof(sessionInitializer));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _throttler = throttler ?? new LoginAttemptThrottler(timeProvider: _timeProvider);
    }

    public async Task<AuthenticationResult> AuthenticateAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return AuthenticationResult.Failed(
                AuthenticationFailureReason.InvalidInput,
                "Username and password are required.");
        }

        string normalizedUsername = username.Trim();

        if (_throttler.IsThrottled(normalizedUsername, out TimeSpan remainingWait))
        {
            int secondsRemaining = Math.Max(1, (int)Math.Ceiling(remainingWait.TotalSeconds));
            return AuthenticationResult.Failed(
                AuthenticationFailureReason.RateLimited,
                $"Too many failed sign-in attempts. Please wait {secondsRemaining} seconds and try again.");
        }

        try
        {
            UserAuthRecord? authRecord = await _authRepository
                .GetAuthRecordByUsernameAsync(normalizedUsername, cancellationToken)
                .ConfigureAwait(false);

            if (authRecord is null)
            {
                _passwordHasher.VerifyPassword(password, DummyPasswordHash.Value);
                _throttler.RecordFailure(normalizedUsername);

                return AuthenticationResult.Failed(
                    AuthenticationFailureReason.InvalidCredentials,
                    GenericInvalidCredentialsMessage);
            }

            bool passwordMatches = _passwordHasher.VerifyPassword(
                password,
                authRecord.PasswordHash,
                out bool needsRehash);

            if (!passwordMatches)
            {
                _throttler.RecordFailure(normalizedUsername);

                return AuthenticationResult.Failed(
                    AuthenticationFailureReason.InvalidCredentials,
                    GenericInvalidCredentialsMessage);
            }

            if (!authRecord.IsActive)
            {
                return AuthenticationResult.Failed(
                    AuthenticationFailureReason.InactiveAccount,
                    "This account is inactive. Please contact an administrator.");
            }

            Role? role = await _roleRepository
                .GetByIdAsync(authRecord.RoleId, cancellationToken)
                .ConfigureAwait(false);

            if (!authRecord.IsRoleActive || role is null || !role.IsActive)
            {
                return AuthenticationResult.Failed(
                    AuthenticationFailureReason.InactiveRole,
                    "Your assigned role is currently inactive. Please contact an administrator.");
            }

            if (needsRehash)
            {
                string upgradedHash = _passwordHasher.HashPassword(password);
                await _authRepository
                    .UpdatePasswordHashAsync(authRecord.UserId, upgradedHash, cancellationToken)
                    .ConfigureAwait(false);
            }

            await _authRepository
                .UpdateLastLoginAsync(authRecord.UserId, cancellationToken)
                .ConfigureAwait(false);

            DateTime authenticatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            User safeUser = new()
            {
                UserId = authRecord.UserId,
                RoleId = role.RoleId,
                RoleName = role.RoleName,
                IsRoleActive = role.IsActive,
                Username = authRecord.Username,
                FullName = authRecord.FullName,
                Email = authRecord.Email,
                Phone = authRecord.Phone,
                IsActive = authRecord.IsActive,
                LastLoginAt = authenticatedAtUtc,
                CreatedAt = authRecord.CreatedAt,
                UpdatedAt = authRecord.UpdatedAt
            };

            _throttler.Reset(normalizedUsername);
            _sessionInitializer.InitializeSession(safeUser, authenticatedAtUtc);

            return AuthenticationResult.Succeeded(safeUser, "Signed in successfully.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            return AuthenticationResult.Failed(
                AuthenticationFailureReason.ServiceUnavailable,
                "Unable to complete sign-in because the database service is unavailable. Please check database connectivity and try again.");
        }
        catch (Exception)
        {
            return AuthenticationResult.Failed(
                AuthenticationFailureReason.ServiceUnavailable,
                "An unexpected error occurred during sign-in. Please try again.");
        }
    }
}
