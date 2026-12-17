using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Internal persistence and transaction contract for User Management operations.
/// </summary>
internal interface IUserManagementStore
{
    Task<IReadOnlyList<User>> SearchUsersAsync(
        UserSearchFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Role>> GetActiveRolesAsync(CancellationToken cancellationToken = default);

    Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task<UserOperationResult> ExecuteAtomicOperationAsync(
        Func<IUserManagementTransactionScope, Task<UserOperationResult>> work,
        CancellationToken cancellationToken = default);

    Task<PasswordOperationResult> ExecutePasswordResetOperationAsync(
        Func<IUserManagementTransactionScope, Task<PasswordOperationResult>> work,
        CancellationToken cancellationToken = default);
}

internal interface IUserManagementTransactionScope : IAsyncDisposable
{
    Task<IReadOnlyList<uint>> LockActiveAdministratorIdsAsync(CancellationToken cancellationToken = default);

    Task<User?> LockUserByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task<Role?> LockRoleByIdAsync(uint roleId, CancellationToken cancellationToken = default);

    Task<bool> UsernameExistsAsync(
        string username,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default);

    Task<bool> EmailExistsAsync(
        string email,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default);

    Task<uint> CreateUserAsync(NewUserRecord record, CancellationToken cancellationToken = default);

    Task<bool> UpdateUserDetailsAsync(UpdateUserDetailsRequest request, CancellationToken cancellationToken = default);

    Task<bool> SetActiveStatusAsync(uint userId, bool isActive, CancellationToken cancellationToken = default);

    Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task<UserAuthRecord?> LockAuthRecordByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task<bool> UpdatePasswordHashIfMatchesAsync(
        uint userId,
        string expectedCurrentHash,
        string newPasswordHash,
        CancellationToken cancellationToken = default);

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}
