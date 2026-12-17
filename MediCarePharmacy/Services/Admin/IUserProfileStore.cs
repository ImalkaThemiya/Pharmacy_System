using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Internal persistence and transaction contract for self-service user profile updates
/// and conditional password changes.
/// </summary>
internal interface IUserProfileStore
{
    Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task<UserOperationResult> ExecuteProfileTransactionAsync(
        Func<IUserProfileTransactionScope, Task<UserOperationResult>> work,
        CancellationToken cancellationToken = default);

    Task<PasswordOperationResult> ExecutePasswordTransactionAsync(
        Func<IUserProfileTransactionScope, Task<PasswordOperationResult>> work,
        CancellationToken cancellationToken = default);
}

internal interface IUserProfileTransactionScope : IAsyncDisposable
{
    Task<User?> LockUserByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task<UserAuthRecord?> LockAuthRecordByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task<bool> EmailExistsAsync(
        string email,
        uint excludeUserId,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateOwnProfileAsync(
        uint userId,
        string fullName,
        string? email,
        string? phone,
        CancellationToken cancellationToken = default);

    Task<bool> UpdatePasswordHashIfMatchesAsync(
        uint userId,
        string expectedCurrentHash,
        string newPasswordHash,
        CancellationToken cancellationToken = default);

    Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}
