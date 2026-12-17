using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Implements self-service profile viewing/updating and conditional PBKDF2-SHA256 password changes
/// for all authenticated roles (<c>Administrator</c>, <c>Pharmacist</c>, <c>Cashier</c>).
/// </summary>
public sealed class UserProfileService : IUserProfileService
{
    private readonly IUserProfileStore _store;
    private readonly ISessionService _sessionService;
    private readonly ISessionInitializer? _sessionInitializer;
    private readonly IAuthorizationService _authorizationService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IPasswordValidator _passwordValidator;

    public UserProfileService()
        : this(new DatabaseConnection(), SessionService.Shared, AuthorizationService.Shared)
    {
    }

    public UserProfileService(
        DatabaseConnection databaseConnection,
        ISessionService sessionService,
        IAuthorizationService authorizationService)
        : this(
            new MySqlUserProfileStore(
                databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection)),
                new UserRepository(databaseConnection),
                new AuthRepository(databaseConnection)),
            sessionService ?? throw new ArgumentNullException(nameof(sessionService)),
            sessionService as ISessionInitializer,
            authorizationService ?? throw new ArgumentNullException(nameof(authorizationService)),
            new PasswordHasher(),
            new PasswordValidator())
    {
    }

    internal UserProfileService(
        IUserProfileStore store,
        ISessionService sessionService,
        ISessionInitializer? sessionInitializer,
        IAuthorizationService authorizationService,
        IPasswordHasher passwordHasher,
        IPasswordValidator passwordValidator)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _sessionInitializer = sessionInitializer;
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _passwordValidator = passwordValidator ?? throw new ArgumentNullException(nameof(passwordValidator));
    }

    public async Task<UserOperationResult> GetCurrentProfileAsync(CancellationToken cancellationToken = default)
    {
        uint currentUserId;
        try
        {
            currentUserId = await _authorizationService
                .RequireAuthenticatedUserIdAsync(Permission.ManageOwnProfile, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return UserOperationResult.Failed(UserOperationFailureReason.Unauthorized, ex.Message);
        }

        try
        {
            User? liveUser = await _store.GetUserByIdAsync(currentUserId, cancellationToken).ConfigureAwait(false);
            if (liveUser is null || !liveUser.IsActive || !liveUser.IsRoleActive)
            {
                _sessionService.ClearSession(SessionEndReason.AccountOrRoleInvalidated);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.Unauthorized,
                    "Your account or assigned role is no longer active.");
            }

            SyncSessionUser(liveUser);
            return UserOperationResult.Succeeded(liveUser, "Profile loaded.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException ex)
        {
            return UserOperationResult.Failed(UserOperationFailureReason.DatabaseUnavailable, ex.Message);
        }
        catch (Exception)
        {
            return UserOperationResult.Failed(
                UserOperationFailureReason.UnexpectedError,
                "Unable to load your profile right now. Please try again.");
        }
    }

    public IReadOnlyDictionary<string, string> ValidateProfileUpdate(UpdateOwnProfileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);
        UserInputValidator.ValidateProfileFields(
            request.FullName,
            username: "placeholder_valid",
            request.Email,
            request.Phone,
            errors);

        errors.Remove("Username");
        return errors;
    }

    public async Task<UserOperationResult> UpdateOwnProfileAsync(
        UpdateOwnProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        uint currentUserId;
        try
        {
            currentUserId = await _authorizationService
                .RequireAuthenticatedUserIdAsync(Permission.ManageOwnProfile, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return UserOperationResult.Failed(UserOperationFailureReason.Unauthorized, ex.Message);
        }

        IReadOnlyDictionary<string, string> fieldErrors = ValidateProfileUpdate(request);
        if (fieldErrors.Count > 0)
        {
            return UserOperationResult.Failed(
                UserOperationFailureReason.ValidationFailed,
                "Please correct the highlighted fields before saving your profile.",
                fieldErrors);
        }

        string normalizedFullName = request.FullName.Trim();
        string? normalizedEmail = UserInputValidator.NormalizeOptional(request.Email);
        string? normalizedPhone = UserInputValidator.NormalizeOptional(request.Phone);

        UserOperationResult result = await _store.ExecuteProfileTransactionAsync(async scope =>
        {
            User? liveUser = await scope.LockUserByIdAsync(currentUserId, cancellationToken).ConfigureAwait(false);
            if (liveUser is null || !liveUser.IsActive || !liveUser.IsRoleActive)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                _sessionService.ClearSession();
                return UserOperationResult.Failed(
                    UserOperationFailureReason.Unauthorized,
                    "Your account or assigned role is inactive.");
            }

            if (normalizedEmail is not null
                && await scope.EmailExistsAsync(normalizedEmail, currentUserId, cancellationToken).ConfigureAwait(false))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.DuplicateEmail,
                    "Another account is already using this email address.",
                    new Dictionary<string, string> { [nameof(UpdateOwnProfileRequest.Email)] = "This email address is already registered." });
            }

            bool updated = await scope.UpdateOwnProfileAsync(
                currentUserId,
                normalizedFullName,
                normalizedEmail,
                normalizedPhone,
                cancellationToken).ConfigureAwait(false);

            if (!updated)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.NotFound,
                    "Your user account could not be updated.");
            }

            User? refreshed = await scope.GetUserByIdAsync(currentUserId, cancellationToken).ConfigureAwait(false);
            if (refreshed is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.UnexpectedError,
                    "Unable to verify updated profile information.");
            }

            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            return UserOperationResult.Succeeded(refreshed, "Profile updated successfully.");
        }, cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess && result.User is not null)
        {
            SyncSessionUser(result.User);
        }

        return result;
    }

    public IReadOnlyDictionary<string, string> ValidateChangePassword(
        ChangePasswordRequest request,
        string? username = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
        {
            errors[nameof(ChangePasswordRequest.CurrentPassword)] = "Current password is required.";
        }

        string? effectiveUsername = string.IsNullOrWhiteSpace(username) ? _sessionService.Username : username;
        PasswordValidationResult validation = _passwordValidator.ValidatePasswordWithConfirmation(
            request.NewPassword,
            request.ConfirmNewPassword,
            effectiveUsername);

        if (!validation.IsValid)
        {
            List<string> newPassErrors = [];
            string? confirmError = null;

            foreach (string err in validation.Errors)
            {
                if (err.Contains("confirmation", StringComparison.OrdinalIgnoreCase))
                {
                    confirmError = err;
                }
                else
                {
                    newPassErrors.Add(err);
                }
            }

            if (newPassErrors.Count > 0)
            {
                errors[nameof(ChangePasswordRequest.NewPassword)] = string.Join(" ", newPassErrors);
            }

            if (confirmError is not null)
            {
                errors[nameof(ChangePasswordRequest.ConfirmNewPassword)] = confirmError;
            }
        }

        if (!string.IsNullOrEmpty(request.CurrentPassword)
            && !string.IsNullOrEmpty(request.NewPassword)
            && string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
        {
            errors[nameof(ChangePasswordRequest.NewPassword)] =
                "New password must be different from your current password.";
        }

        return errors;
    }

    public async Task<PasswordOperationResult> ChangeOwnPasswordAsync(
        ChangePasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        uint currentUserId;
        try
        {
            currentUserId = await _authorizationService
                .RequireAuthenticatedUserIdAsync(Permission.ManageOwnProfile, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return PasswordOperationResult.Failed(PasswordOperationFailureReason.Unauthorized, ex.Message);
        }

        IReadOnlyDictionary<string, string> errors = ValidateChangePassword(request, _sessionService.Username);
        if (errors.Count > 0)
        {
            return PasswordOperationResult.Failed(
                PasswordOperationFailureReason.ValidationFailed,
                "Please resolve the highlighted password validation errors.",
                errors);
        }

        PasswordOperationResult result = await _store.ExecutePasswordTransactionAsync(async scope =>
        {
            UserAuthRecord? authRecord = await scope
                .LockAuthRecordByIdAsync(currentUserId, cancellationToken)
                .ConfigureAwait(false);

            if (authRecord is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                _sessionService.ClearSession();
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.NotFound,
                    "Your user account could not be found.");
            }

            if (!authRecord.IsActive || !authRecord.IsRoleActive)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                _sessionService.ClearSession();
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.InactiveAccount,
                    "Your account or assigned role is inactive. Contact an administrator.");
            }

            if (!_passwordHasher.VerifyPassword(request.CurrentPassword, authRecord.PasswordHash))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.InvalidCurrentPassword,
                    "Your current password is incorrect.",
                    new Dictionary<string, string>
                    {
                        [nameof(ChangePasswordRequest.CurrentPassword)] = "Current password is incorrect."
                    });
            }

            if (_passwordHasher.VerifyPassword(request.NewPassword, authRecord.PasswordHash))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.PasswordReused,
                    "New password cannot reuse your current password.",
                    new Dictionary<string, string>
                    {
                        [nameof(ChangePasswordRequest.NewPassword)] = "Choose a password different from your current password."
                    });
            }

            string newHash = _passwordHasher.HashPassword(request.NewPassword);
            bool updated = await scope.UpdatePasswordHashIfMatchesAsync(
                currentUserId,
                expectedCurrentHash: authRecord.PasswordHash,
                newPasswordHash: newHash,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!updated)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.ConcurrentModification,
                    "Your credentials were modified by another request. Please try again.");
            }

            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            return PasswordOperationResult.Succeeded(
                "Password changed successfully. Please sign in again with your new password.",
                requiresReauthentication: true);
        }, cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess && result.RequiresReauthentication)
        {
            _sessionService.ClearSession(SessionEndReason.CredentialsChanged);
        }

        return result;
    }

    private void SyncSessionUser(User updatedUser)
    {
        if (_sessionInitializer is not null && updatedUser.IsActive && updatedUser.IsRoleActive)
        {
            DateTime authTimestamp = _sessionService.AuthenticatedAtUtc ?? DateTime.UtcNow;
            _sessionInitializer.InitializeSession(updatedUser, authTimestamp);
        }
    }
}
