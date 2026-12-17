using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Implements Administrator-only user management with RBAC revalidation, PBKDF2-SHA256 hashing,
/// self-protection, and transactional last-Administrator enforcement.
/// </summary>
public sealed class UserManagementService : IUserManagementService
{
    private readonly IUserManagementStore _store;
    private readonly IAuthorizationService _authorizationService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IPasswordValidator _passwordValidator;

    public UserManagementService()
        : this(new DatabaseConnection(), AuthorizationService.Shared)
    {
    }

    public UserManagementService(DatabaseConnection databaseConnection, IAuthorizationService authorizationService)
        : this(
            new MySqlUserManagementStore(
                databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection)),
                new UserRepository(databaseConnection),
                new RoleRepository(databaseConnection)),
            authorizationService ?? throw new ArgumentNullException(nameof(authorizationService)),
            new PasswordHasher(),
            new PasswordValidator())
    {
    }

    internal UserManagementService(
        IUserManagementStore store,
        IAuthorizationService authorizationService,
        IPasswordHasher passwordHasher,
        IPasswordValidator passwordValidator)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _passwordValidator = passwordValidator ?? throw new ArgumentNullException(nameof(passwordValidator));
    }

    public async Task<UserListResult> LoadUsersAsync(
        UserSearchFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _authorizationService
                .RequirePermissionAsync(Permission.ManageUsers, cancellationToken)
                .ConfigureAwait(false);

            IReadOnlyList<User> allUsers = await _store
                .SearchUsersAsync(new UserSearchFilter(), cancellationToken)
                .ConfigureAwait(false);

            UserSummaryStatistics summary = ComputeSummary(allUsers);

            bool hasFilter = filter is not null
                && (!string.IsNullOrWhiteSpace(filter.SearchText)
                    || filter.RoleId.HasValue
                    || filter.IsActive.HasValue);

            IReadOnlyList<User> visibleUsers = hasFilter
                ? await _store.SearchUsersAsync(filter!, cancellationToken).ConfigureAwait(false)
                : allUsers;

            return UserListResult.Succeeded(visibleUsers, summary);
        }
        catch (AuthorizationDeniedException ex)
        {
            return UserListResult.Failed(UserOperationFailureReason.Unauthorized, ex.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException ex)
        {
            return UserListResult.Failed(UserOperationFailureReason.DatabaseUnavailable, ex.Message);
        }
        catch (Exception)
        {
            return UserListResult.Failed(
                UserOperationFailureReason.UnexpectedError,
                "Unable to load user accounts right now. Please verify database connectivity and try again.");
        }
    }

    public async Task<IReadOnlyList<Role>> GetActiveRolesAsync(CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageUsers, cancellationToken)
            .ConfigureAwait(false);

        return await _store.GetActiveRolesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<User?> GetUserDetailsAsync(uint userId, CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageUsers, cancellationToken)
            .ConfigureAwait(false);

        if (userId == 0)
        {
            return null;
        }

        return await _store.GetUserByIdAsync(userId, cancellationToken).ConfigureAwait(false);
    }

    public IReadOnlyDictionary<string, string> ValidateCreateRequest(CreateUserRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);
        UserInputValidator.ValidateProfileFields(
            request.FullName,
            request.Username,
            request.Email,
            request.Phone,
            errors);

        if (request.RoleId == 0)
        {
            errors[nameof(CreateUserRequest.RoleId)] = "Please select an active role.";
        }

        PasswordValidationResult passwordValidation = _passwordValidator.ValidatePasswordWithConfirmation(
            request.Password,
            request.ConfirmPassword,
            request.Username?.Trim());

        if (!passwordValidation.IsValid)
        {
            List<string> passwordErrors = [];
            string? confirmError = null;

            foreach (string err in passwordValidation.Errors)
            {
                if (err.Contains("confirmation", StringComparison.OrdinalIgnoreCase))
                {
                    confirmError = err;
                }
                else
                {
                    passwordErrors.Add(err);
                }
            }

            if (passwordErrors.Count > 0)
            {
                errors[nameof(CreateUserRequest.Password)] = string.Join(" ", passwordErrors);
            }

            if (confirmError is not null)
            {
                errors[nameof(CreateUserRequest.ConfirmPassword)] = confirmError;
            }
        }

        return errors;
    }

    public IReadOnlyDictionary<string, string> ValidateEditRequest(EditUserRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);
        UserInputValidator.ValidateProfileFields(
            request.FullName,
            request.Username,
            request.Email,
            request.Phone,
            errors);

        if (request.UserId == 0)
        {
            errors[nameof(EditUserRequest.UserId)] = "Invalid user selection.";
        }

        if (request.RoleId == 0)
        {
            errors[nameof(EditUserRequest.RoleId)] = "Please select an active role.";
        }

        return errors;
    }

    public async Task<UserOperationResult> CreateUserAsync(
        CreateUserRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            await _authorizationService
                .RequireAuthenticatedUserIdAsync(Permission.ManageUsers, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return UserOperationResult.Failed(UserOperationFailureReason.Unauthorized, ex.Message);
        }

        IReadOnlyDictionary<string, string> fieldErrors = ValidateCreateRequest(request);
        if (fieldErrors.Count > 0)
        {
            return UserOperationResult.Failed(
                UserOperationFailureReason.ValidationFailed,
                "Please correct the highlighted fields before creating the user account.",
                fieldErrors);
        }

        string normalizedUsername = request.Username.Trim();
        string normalizedFullName = request.FullName.Trim();
        string? normalizedEmail = UserInputValidator.NormalizeOptional(request.Email);
        string? normalizedPhone = UserInputValidator.NormalizeOptional(request.Phone);

        return await _store.ExecuteAtomicOperationAsync(async scope =>
        {
            Role? selectedRole = await scope
                .LockRoleByIdAsync(request.RoleId, cancellationToken)
                .ConfigureAwait(false);

            if (selectedRole is null || !selectedRole.IsActive || !SystemRoleNames.TryParse(selectedRole.RoleName, out _))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.InvalidOrInactiveRole,
                    "The selected role does not exist or is inactive.",
                    new Dictionary<string, string> { [nameof(CreateUserRequest.RoleId)] = "Select an active system role." });
            }

            if (await scope.UsernameExistsAsync(normalizedUsername, null, cancellationToken).ConfigureAwait(false))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.DuplicateUsername,
                    "A user account with this username already exists.",
                    new Dictionary<string, string> { [nameof(CreateUserRequest.Username)] = "This username is already taken." });
            }

            if (normalizedEmail is not null
                && await scope.EmailExistsAsync(normalizedEmail, null, cancellationToken).ConfigureAwait(false))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.DuplicateEmail,
                    "A user account with this email address already exists.",
                    new Dictionary<string, string> { [nameof(CreateUserRequest.Email)] = "This email address is already registered." });
            }

            string passwordHash = _passwordHasher.HashPassword(request.Password);
            uint newUserId = await scope.CreateUserAsync(new NewUserRecord
            {
                RoleId = selectedRole.RoleId,
                Username = normalizedUsername,
                PasswordHash = passwordHash,
                FullName = normalizedFullName,
                Email = normalizedEmail,
                Phone = normalizedPhone,
                IsActive = request.IsActive
            }, cancellationToken).ConfigureAwait(false);

            User? createdUser = await scope.GetUserByIdAsync(newUserId, cancellationToken).ConfigureAwait(false);
            if (createdUser is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.UnexpectedError,
                    "Unable to verify the newly created user account. Changes were rolled back.");
            }

            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            return UserOperationResult.Succeeded(
                createdUser,
                $"User account '{createdUser.Username}' created successfully.");
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<UserOperationResult> UpdateUserAsync(
        EditUserRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        uint actingAdminUserId;
        try
        {
            actingAdminUserId = await _authorizationService
                .RequireAuthenticatedUserIdAsync(Permission.ManageUsers, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return UserOperationResult.Failed(UserOperationFailureReason.Unauthorized, ex.Message);
        }

        IReadOnlyDictionary<string, string> fieldErrors = ValidateEditRequest(request);
        if (fieldErrors.Count > 0)
        {
            return UserOperationResult.Failed(
                UserOperationFailureReason.ValidationFailed,
                "Please correct the highlighted fields before saving changes.",
                fieldErrors);
        }

        string normalizedUsername = request.Username.Trim();
        string normalizedFullName = request.FullName.Trim();
        string? normalizedEmail = UserInputValidator.NormalizeOptional(request.Email);
        string? normalizedPhone = UserInputValidator.NormalizeOptional(request.Phone);

        return await _store.ExecuteAtomicOperationAsync(async scope =>
        {
            // Lock active administrator rows, target user, and target role consistently
            // to serialize concurrent role/status modifications.
            IReadOnlyList<uint> activeAdminIds = await scope
                .LockActiveAdministratorIdsAsync(cancellationToken)
                .ConfigureAwait(false);

            User? targetUser = await scope
                .LockUserByIdAsync(request.UserId, cancellationToken)
                .ConfigureAwait(false);

            if (targetUser is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.NotFound,
                    "The selected user account could not be found.");
            }

            Role? targetRole = await scope
                .LockRoleByIdAsync(request.RoleId, cancellationToken)
                .ConfigureAwait(false);

            if (targetRole is null || !targetRole.IsActive || !SystemRoleNames.TryParse(targetRole.RoleName, out _))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.InvalidOrInactiveRole,
                    "The selected role does not exist or is inactive.",
                    new Dictionary<string, string> { [nameof(EditUserRequest.RoleId)] = "Select an active system role." });
            }

            bool targetBecomesAdministrator = string.Equals(
                targetRole.RoleName,
                SystemRoleNames.Administrator,
                StringComparison.OrdinalIgnoreCase);

            if (targetUser.UserId == actingAdminUserId)
            {
                if (!request.IsActive)
                {
                    await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return UserOperationResult.Failed(
                        UserOperationFailureReason.SelfActionForbidden,
                        "You cannot deactivate your own currently signed-in account.");
                }

                if (!targetBecomesAdministrator)
                {
                    await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return UserOperationResult.Failed(
                        UserOperationFailureReason.SelfActionForbidden,
                        "You cannot remove the Administrator role from your own currently signed-in account.");
                }
            }

            bool wasActiveAdministrator = IsActiveAdministrator(targetUser);
            bool remainsActiveAdministrator = request.IsActive && targetBecomesAdministrator && targetRole.IsActive;

            if (wasActiveAdministrator && !remainsActiveAdministrator)
            {
                bool anotherActiveAdminRemains = activeAdminIds.Any(id => id != targetUser.UserId);
                if (!anotherActiveAdminRemains)
                {
                    await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return UserOperationResult.Failed(
                        UserOperationFailureReason.LastAdministratorProtected,
                        "Cannot deactivate or demote the last active Administrator account. At least one active Administrator must remain.");
                }
            }

            if (await scope.UsernameExistsAsync(normalizedUsername, request.UserId, cancellationToken).ConfigureAwait(false))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.DuplicateUsername,
                    "A user account with this username already exists.",
                    new Dictionary<string, string> { [nameof(EditUserRequest.Username)] = "This username is already taken." });
            }

            if (normalizedEmail is not null
                && await scope.EmailExistsAsync(normalizedEmail, request.UserId, cancellationToken).ConfigureAwait(false))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.DuplicateEmail,
                    "A user account with this email address already exists.",
                    new Dictionary<string, string> { [nameof(EditUserRequest.Email)] = "This email address is already registered." });
            }

            bool updated = await scope.UpdateUserDetailsAsync(new UpdateUserDetailsRequest
            {
                UserId = request.UserId,
                RoleId = targetRole.RoleId,
                Username = normalizedUsername,
                FullName = normalizedFullName,
                Email = normalizedEmail,
                Phone = normalizedPhone,
                IsActive = request.IsActive
            }, cancellationToken).ConfigureAwait(false);

            if (!updated)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.NotFound,
                    "The user account could not be updated because it no longer exists.");
            }

            User? refreshedUser = await scope.GetUserByIdAsync(request.UserId, cancellationToken).ConfigureAwait(false);
            if (refreshedUser is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.UnexpectedError,
                    "Unable to verify updated user account details. Changes were rolled back.");
            }

            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            return UserOperationResult.Succeeded(
                refreshedUser,
                $"User account '{refreshedUser.Username}' updated successfully.");
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<UserOperationResult> SetUserActiveStatusAsync(
        uint userId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        uint actingAdminUserId;
        try
        {
            actingAdminUserId = await _authorizationService
                .RequireAuthenticatedUserIdAsync(Permission.ManageUsers, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return UserOperationResult.Failed(UserOperationFailureReason.Unauthorized, ex.Message);
        }

        if (userId == 0)
        {
            return UserOperationResult.Failed(
                UserOperationFailureReason.ValidationFailed,
                "Please select a valid user account.");
        }

        return await _store.ExecuteAtomicOperationAsync(async scope =>
        {
            IReadOnlyList<uint> activeAdminIds = await scope
                .LockActiveAdministratorIdsAsync(cancellationToken)
                .ConfigureAwait(false);

            User? targetUser = await scope
                .LockUserByIdAsync(userId, cancellationToken)
                .ConfigureAwait(false);

            if (targetUser is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.NotFound,
                    "The selected user account could not be found.");
            }

            if (!isActive && targetUser.UserId == actingAdminUserId)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.SelfActionForbidden,
                    "You cannot deactivate your own currently signed-in account.");
            }

            if (!isActive && IsActiveAdministrator(targetUser))
            {
                bool anotherActiveAdminRemains = activeAdminIds.Any(id => id != targetUser.UserId);
                if (!anotherActiveAdminRemains)
                {
                    await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return UserOperationResult.Failed(
                        UserOperationFailureReason.LastAdministratorProtected,
                        "Cannot deactivate the last active Administrator account. At least one active Administrator must remain.");
                }
            }

            if (isActive && !targetUser.IsRoleActive)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.InvalidOrInactiveRole,
                    "Cannot activate this user because their assigned role is currently inactive.");
            }

            bool updated = await scope
                .SetActiveStatusAsync(userId, isActive, cancellationToken)
                .ConfigureAwait(false);

            if (!updated)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.NotFound,
                    "The selected user account could not be updated.");
            }

            User? refreshedUser = await scope.GetUserByIdAsync(userId, cancellationToken).ConfigureAwait(false);
            if (refreshedUser is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return UserOperationResult.Failed(
                    UserOperationFailureReason.UnexpectedError,
                    "Unable to verify updated user account status. Changes were rolled back.");
            }

            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            string actionLabel = isActive ? "activated" : "deactivated";
            return UserOperationResult.Succeeded(
                refreshedUser,
                $"User account '{refreshedUser.Username}' {actionLabel} successfully.");
        }, cancellationToken).ConfigureAwait(false);
    }

    public IReadOnlyDictionary<string, string> ValidateResetPassword(AdminResetPasswordRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        if (request.TargetUserId == 0)
        {
            errors[nameof(AdminResetPasswordRequest.TargetUserId)] = "Please select a valid user account.";
        }

        if (string.IsNullOrWhiteSpace(request.AdministratorCurrentPassword))
        {
            errors[nameof(AdminResetPasswordRequest.AdministratorCurrentPassword)] =
                "Enter your current Administrator password to confirm this reset.";
        }

        PasswordValidationResult validation = _passwordValidator.ValidatePasswordWithConfirmation(
            request.NewPassword,
            request.ConfirmNewPassword,
            request.TargetUsername);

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
                errors[nameof(AdminResetPasswordRequest.NewPassword)] = string.Join(" ", newPassErrors);
            }

            if (confirmError is not null)
            {
                errors[nameof(AdminResetPasswordRequest.ConfirmNewPassword)] = confirmError;
            }
        }

        return errors;
    }

    public async Task<PasswordOperationResult> ResetUserPasswordAsync(
        AdminResetPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        uint actingAdminUserId;
        try
        {
            actingAdminUserId = await _authorizationService
                .RequireAuthenticatedUserIdAsync(Permission.ManageUsers, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return PasswordOperationResult.Failed(PasswordOperationFailureReason.Unauthorized, ex.Message);
        }

        if (request.TargetUserId == actingAdminUserId)
        {
            return PasswordOperationResult.Failed(
                PasswordOperationFailureReason.SelfResetNotAllowed,
                "Use the Change Password workflow in My Profile to update your own Administrator password.");
        }

        IReadOnlyDictionary<string, string> errors = ValidateResetPassword(request);
        if (errors.Count > 0)
        {
            return PasswordOperationResult.Failed(
                PasswordOperationFailureReason.ValidationFailed,
                "Please resolve the highlighted validation errors before resetting the password.",
                errors);
        }

        return await _store.ExecutePasswordResetOperationAsync(async scope =>
        {
            UserAuthRecord? adminAuthRecord = await scope
                .LockAuthRecordByIdAsync(actingAdminUserId, cancellationToken)
                .ConfigureAwait(false);

            if (adminAuthRecord is null
                || !adminAuthRecord.IsActive
                || !adminAuthRecord.IsRoleActive
                || !string.Equals(adminAuthRecord.RoleName, SystemRoleNames.Administrator, StringComparison.OrdinalIgnoreCase))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.Unauthorized,
                    AuthorizationDeniedException.DefaultMessage);
            }

            if (!_passwordHasher.VerifyPassword(request.AdministratorCurrentPassword, adminAuthRecord.PasswordHash))
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.InvalidCurrentPassword,
                    "Administrator password confirmation failed. Verify your current password and try again.",
                    new Dictionary<string, string>
                    {
                        [nameof(AdminResetPasswordRequest.AdministratorCurrentPassword)] = "Administrator current password is incorrect."
                    });
            }

            UserAuthRecord? targetAuthRecord = await scope
                .LockAuthRecordByIdAsync(request.TargetUserId, cancellationToken)
                .ConfigureAwait(false);

            if (targetAuthRecord is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.NotFound,
                    "The selected user account could not be found.");
            }

            if (!targetAuthRecord.IsActive || !targetAuthRecord.IsRoleActive)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.InactiveAccount,
                    "Cannot reset password for an inactive user account or inactive role. Activate the account first.");
            }

            // Re-validate against authoritative DB username in case UI target username differed.
            PasswordValidationResult authoritativeValidation = _passwordValidator.ValidatePasswordWithConfirmation(
                request.NewPassword,
                request.ConfirmNewPassword,
                targetAuthRecord.Username);

            if (!authoritativeValidation.IsValid)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.ValidationFailed,
                    authoritativeValidation.ErrorMessage,
                    new Dictionary<string, string>
                    {
                        [nameof(AdminResetPasswordRequest.NewPassword)] = authoritativeValidation.ErrorMessage
                    });
            }

            string newHash = _passwordHasher.HashPassword(request.NewPassword);
            bool updated = await scope.UpdatePasswordHashIfMatchesAsync(
                targetAuthRecord.UserId,
                expectedCurrentHash: targetAuthRecord.PasswordHash,
                newPasswordHash: newHash,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!updated)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PasswordOperationResult.Failed(
                    PasswordOperationFailureReason.ConcurrentModification,
                    "The user's credentials were modified concurrently. Please try again.");
            }

            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            return PasswordOperationResult.Succeeded(
                $"Password for '{targetAuthRecord.Username}' has been reset successfully.");
        }, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsActiveAdministrator(User user) =>
        user.IsActive
        && user.IsRoleActive
        && string.Equals(user.RoleName, SystemRoleNames.Administrator, StringComparison.OrdinalIgnoreCase);

    private static UserSummaryStatistics ComputeSummary(IReadOnlyList<User> users)
    {
        int total = users.Count;
        int active = 0;
        int inactive = 0;
        int admins = 0;

        foreach (User user in users)
        {
            if (user.IsActive)
            {
                active++;
            }
            else
            {
                inactive++;
            }

            if (string.Equals(user.RoleName, SystemRoleNames.Administrator, StringComparison.OrdinalIgnoreCase)
                && user.IsActive)
            {
                admins++;
            }
        }

        return new UserSummaryStatistics(total, active, inactive, admins);
    }
}
