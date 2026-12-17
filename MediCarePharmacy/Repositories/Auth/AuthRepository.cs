using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Auth;

/// <summary>
/// MySQL implementation of <see cref="IAuthRepository"/> backed by <see cref="DatabaseConnection"/>.
/// </summary>
internal sealed class AuthRepository : IAuthRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public AuthRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public Task<UserAuthRecord?> GetAuthRecordByUsernameAsync(
        string username,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return Task.FromResult<UserAuthRecord?>(null);
        }

        string normalizedUsername = username.Trim();

        return RepositoryExecutionHelper.ExecuteAsync(_databaseConnection, async connection =>
        {
            const string sql = """
                SELECT
                    u.user_id,
                    u.role_id,
                    r.role_name,
                    r.is_active AS role_is_active,
                    u.username,
                    u.password_hash,
                    u.full_name,
                    u.email,
                    u.phone,
                    u.is_active,
                    u.last_login_at,
                    u.created_at,
                    u.updated_at
                FROM users u
                INNER JOIN roles r ON r.role_id = u.role_id
                WHERE u.username = @username
                LIMIT 1;
                """;

            await using MySqlCommand command = new(sql, connection);
            command.Parameters.Add("@username", MySqlDbType.VarChar, 50).Value = normalizedUsername;

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return IdentityDataMapper.ReadUserAuthRecord(reader);
        }, cancellationToken);
    }

    public Task<UserAuthRecord?> GetAuthRecordByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == 0)
        {
            return Task.FromResult<UserAuthRecord?>(null);
        }

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(_databaseConnection, connection, async () =>
        {
            const string sql = """
                SELECT
                    u.user_id,
                    u.role_id,
                    r.role_name,
                    r.is_active AS role_is_active,
                    u.username,
                    u.password_hash,
                    u.full_name,
                    u.email,
                    u.phone,
                    u.is_active,
                    u.last_login_at,
                    u.created_at,
                    u.updated_at
                FROM users u
                INNER JOIN roles r ON r.role_id = u.role_id
                WHERE u.user_id = @userId
                LIMIT 1
                FOR UPDATE;
                """;

            await using MySqlCommand command = new(sql, connection, transaction);
            command.Parameters.Add("@userId", MySqlDbType.UInt32).Value = userId;

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return IdentityDataMapper.ReadUserAuthRecord(reader);
        });
    }

    public Task<bool> AnyUsersExistAsync(CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => IdentityDataMapper.AnyUsersExistCoreAsync(connection, null, lockForUpdate: false, cancellationToken),
            cancellationToken);
    }

    public Task<bool> AnyUsersExistForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => IdentityDataMapper.AnyUsersExistCoreAsync(connection, transaction, lockForUpdate: true, cancellationToken));
    }

    public Task<bool> UpdateLastLoginAsync(uint userId, CancellationToken cancellationToken = default)
    {
        if (userId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(userId), "User ID must be greater than zero.");
        }

        return RepositoryExecutionHelper.ExecuteAsync(_databaseConnection, async connection =>
        {
            const string sql = """
                UPDATE users
                SET last_login_at = CURRENT_TIMESTAMP
                WHERE user_id = @userId;
                """;

            await using MySqlCommand command = new(sql, connection);
            command.Parameters.Add("@userId", MySqlDbType.UInt32).Value = userId;

            int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return affectedRows == 1;
        }, cancellationToken);
    }

    public Task<bool> UpdatePasswordHashAsync(
        uint userId,
        string newPasswordHash,
        CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => IdentityDataMapper.UpdatePasswordHashCoreAsync(
                connection,
                null,
                userId,
                newPasswordHash,
                cancellationToken),
            cancellationToken);
    }

    public Task<bool> UpdatePasswordHashAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        string newPasswordHash,
        CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => IdentityDataMapper.UpdatePasswordHashCoreAsync(
                connection,
                transaction,
                userId,
                newPasswordHash,
                cancellationToken));
    }

    public Task<bool> UpdatePasswordHashIfMatchesAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        string expectedCurrentHash,
        string newPasswordHash,
        CancellationToken cancellationToken = default)
    {
        if (userId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(userId), "User ID must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(expectedCurrentHash))
        {
            throw new ArgumentException("Expected current hash cannot be empty.", nameof(expectedCurrentHash));
        }

        if (string.IsNullOrWhiteSpace(newPasswordHash))
        {
            throw new ArgumentException("New password hash cannot be empty.", nameof(newPasswordHash));
        }

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(_databaseConnection, connection, async () =>
        {
            const string sql = """
                UPDATE users
                SET password_hash = @newPasswordHash
                WHERE user_id = @userId
                  AND password_hash = @expectedCurrentHash;
                """;

            await using MySqlCommand command = new(sql, connection, transaction);
            command.Parameters.Add("@newPasswordHash", MySqlDbType.VarChar, 255).Value = newPasswordHash;
            command.Parameters.Add("@userId", MySqlDbType.UInt32).Value = userId;
            command.Parameters.Add("@expectedCurrentHash", MySqlDbType.VarChar, 255).Value = expectedCurrentHash;

            int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return affectedRows == 1;
        });
    }
}
