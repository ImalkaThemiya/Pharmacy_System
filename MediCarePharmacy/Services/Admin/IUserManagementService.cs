using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Authorized application service for Administrator user management (CRUD, search/filter,
/// soft activation/deactivation, and atomic last-Administrator protection).
/// </summary>
public interface IUserManagementService
{
    Task<UserListResult> LoadUsersAsync(
        UserSearchFilter? filter = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Role>> GetActiveRolesAsync(CancellationToken cancellationToken = default);

    Task<User?> GetUserDetailsAsync(uint userId, CancellationToken cancellationToken = default);

    IReadOnlyDictionary<string, string> ValidateCreateRequest(CreateUserRequest request);

    IReadOnlyDictionary<string, string> ValidateEditRequest(EditUserRequest request);

    Task<UserOperationResult> CreateUserAsync(
        CreateUserRequest request,
        CancellationToken cancellationToken = default);

    Task<UserOperationResult> UpdateUserAsync(
        EditUserRequest request,
        CancellationToken cancellationToken = default);

    Task<UserOperationResult> SetUserActiveStatusAsync(
        uint userId,
        bool isActive,
        CancellationToken cancellationToken = default);

    IReadOnlyDictionary<string, string> ValidateResetPassword(AdminResetPasswordRequest request);

    Task<PasswordOperationResult> ResetUserPasswordAsync(
        AdminResetPasswordRequest request,
        CancellationToken cancellationToken = default);
}
