using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Internal persistence and transaction abstraction for first-time Administrator provisioning.
/// Separates atomic MySQL transaction/locking primitives so concurrency and rollback paths
/// can be verified deterministically without modifying the live database.
/// </summary>
internal interface IProvisioningStore
{
    Task<SystemInitializationCheckResult> CheckInitializationStatusAsync(
        CancellationToken cancellationToken = default);

    Task<AdministratorSetupResult> ExecuteAtomicProvisioningAsync(
        Func<IProvisioningTransactionScope, Task<AdministratorSetupResult>> work,
        CancellationToken cancellationToken = default);
}

internal interface IProvisioningTransactionScope : IAsyncDisposable
{
    Task<Role?> LockAdministratorRoleAsync(CancellationToken cancellationToken = default);

    Task<bool> AnyUsersExistAsync(CancellationToken cancellationToken = default);

    Task<uint> CreateAdministratorAsync(NewUserRecord record, CancellationToken cancellationToken = default);

    Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}
