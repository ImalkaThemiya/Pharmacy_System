using MediCarePharmacy.Models;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Auth;

/// <summary>
/// Internal data-access contract for authentication, startup administrator checks, and credential updates.
/// </summary>
internal interface IAuthRepository
{
    /// <summary>
    /// Retrieves the full authentication record (including <c>password_hash</c>) for the given username.
    /// </summary>
    Task<UserAuthRecord?> GetAuthRecordByUsernameAsync(string username, CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether at least one user account exists in the <c>users</c> table.
    /// </summary>
    Task<bool> AnyUsersExistAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Transaction-aware check with row locking (<c>FOR UPDATE</c>) for atomic first-time administrator setup.
    /// </summary>
    Task<bool> AnyUsersExistForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates <c>users.last_login_at</c> using the database server's current timestamp.
    /// </summary>
    Task<bool> UpdateLastLoginAsync(uint userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the stored salted password hash for an existing user.
    /// </summary>
    Task<bool> UpdatePasswordHashAsync(uint userId, string newPasswordHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transaction-aware update of the stored salted password hash for an existing user.
    /// </summary>
    Task<bool> UpdatePasswordHashAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        string newPasswordHash,
        CancellationToken cancellationToken = default);
}
