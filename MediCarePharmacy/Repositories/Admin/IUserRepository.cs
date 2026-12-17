using MediCarePharmacy.Models;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Admin;

/// <summary>
/// Internal data-access contract for user administration queries and credential-safe user persistence.
/// Write operations are intentionally internal to authorized application services.
/// </summary>
internal interface IUserRepository
{
    Task<User?> GetByIdAsync(uint userId, CancellationToken cancellationToken = default);

    Task<User?> GetByIdAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        CancellationToken cancellationToken = default);

    Task<User?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<User>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<User>> SearchAsync(UserSearchFilter filter, CancellationToken cancellationToken = default);

    Task<bool> UsernameExistsAsync(
        string username,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default);

    Task<bool> UsernameExistsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string username,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default);

    Task<bool> EmailExistsAsync(
        string email,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default);

    Task<bool> EmailExistsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string email,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default);

    Task<bool> AnyUsersExistAsync(CancellationToken cancellationToken = default);

    Task<int> GetActiveAdministratorCountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks active administrator user rows (<c>FOR UPDATE</c>) within an active transaction
    /// to enforce last-administrator protection atomically.
    /// </summary>
    Task<IReadOnlyList<uint>> GetActiveAdministratorIdsForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(NewUserRecord newUser, CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        NewUserRecord newUser,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateDetailsAsync(UpdateUserDetailsRequest request, CancellationToken cancellationToken = default);

    Task<bool> UpdateDetailsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        UpdateUserDetailsRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates only personal contact fields (<c>full_name</c>, <c>email</c>, <c>phone</c>)
    /// without touching <c>role_id</c>, <c>username</c>, <c>is_active</c>, or <c>password_hash</c>.
    /// </summary>
    Task<bool> UpdateOwnProfileAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        string fullName,
        string? email,
        string? phone,
        CancellationToken cancellationToken = default);

    Task<bool> UpdatePasswordHashAsync(
        uint userId,
        string newPasswordHash,
        CancellationToken cancellationToken = default);

    Task<bool> UpdatePasswordHashAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        string newPasswordHash,
        CancellationToken cancellationToken = default);

    Task<bool> SetActiveStatusAsync(uint userId, bool isActive, CancellationToken cancellationToken = default);

    Task<bool> SetActiveStatusAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        bool isActive,
        CancellationToken cancellationToken = default);
}
