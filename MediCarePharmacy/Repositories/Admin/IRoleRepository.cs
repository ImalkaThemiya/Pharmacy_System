using MediCarePharmacy.Models;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Admin;

/// <summary>
/// Internal data-access contract for reading and resolving system roles without hardcoded database IDs.
/// </summary>
internal interface IRoleRepository
{
    Task<IReadOnlyList<Role>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Role>> GetActiveAsync(CancellationToken cancellationToken = default);

    Task<Role?> GetByIdAsync(uint roleId, CancellationToken cancellationToken = default);

    Task<Role?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint roleId,
        CancellationToken cancellationToken = default);

    Task<Role?> GetByNameAsync(string roleName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves one of the canonical system roles (<c>Administrator</c>, <c>Pharmacist</c>, <c>Cashier</c>)
    /// by <c>role_name</c> without relying on hardcoded <c>role_id</c> values.
    /// </summary>
    Task<Role> GetSystemRoleAsync(SystemRole systemRole, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transaction-aware resolution of a canonical system role by <c>role_name</c>.
    /// </summary>
    Task<Role> GetSystemRoleAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        SystemRole systemRole,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks and retrieves a canonical system role row (<c>FOR UPDATE</c>) within an active transaction,
    /// returning <c>null</c> if the role row does not exist.
    /// </summary>
    Task<Role?> GetSystemRoleForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        SystemRole systemRole,
        CancellationToken cancellationToken = default);
}
