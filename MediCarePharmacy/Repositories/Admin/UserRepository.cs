using System.Text;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Auth;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Admin;

/// <summary>
/// MySQL implementation of <see cref="IUserRepository"/> backed by <see cref="DatabaseConnection"/>.
/// Never exposes <c>password_hash</c> on returned <see cref="User"/> instances and never issues physical deletes.
/// </summary>
internal sealed class UserRepository : IUserRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public UserRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public Task<User?> GetByIdAsync(uint userId, CancellationToken cancellationToken = default)
    {
        if (userId == 0)
        {
            return Task.FromResult<User?>(null);
        }

        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => GetByIdCoreAsync(connection, null, userId, lockForUpdate: false, cancellationToken),
            cancellationToken);
    }

    public Task<User?> GetByIdAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == 0)
        {
            return Task.FromResult<User?>(null);
        }

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => GetByIdCoreAsync(connection, transaction, userId, lockForUpdate: false, cancellationToken));
    }

    public Task<User?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == 0)
        {
            return Task.FromResult<User?>(null);
        }

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => GetByIdCoreAsync(connection, transaction, userId, lockForUpdate: true, cancellationToken));
    }

    public Task<IReadOnlyList<User>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return SearchAsync(new UserSearchFilter(), cancellationToken);
    }

    public Task<IReadOnlyList<User>> SearchAsync(
        UserSearchFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return RepositoryExecutionHelper.ExecuteAsync(_databaseConnection, async connection =>
        {
            StringBuilder sqlBuilder = new();
            sqlBuilder.AppendLine(IdentityDataMapper.SelectSafeUserColumns);
            sqlBuilder.AppendLine("WHERE 1 = 1");

            await using MySqlCommand command = new() { Connection = connection };

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                string escaped = RepositoryExecutionHelper.EscapeLikePattern(filter.SearchText.Trim());
                sqlBuilder.AppendLine(
                    "  AND (u.username LIKE @searchPattern ESCAPE '|' " +
                    "OR u.full_name LIKE @searchPattern ESCAPE '|' " +
                    "OR u.email LIKE @searchPattern ESCAPE '|' " +
                    "OR u.phone LIKE @searchPattern ESCAPE '|')");
                command.Parameters.Add("@searchPattern", MySqlDbType.VarChar, 200).Value = $"%{escaped}%";
            }

            if (filter.RoleId.HasValue)
            {
                sqlBuilder.AppendLine("  AND u.role_id = @roleId");
                command.Parameters.Add("@roleId", MySqlDbType.UInt32).Value = filter.RoleId.Value;
            }

            if (filter.IsActive.HasValue)
            {
                sqlBuilder.AppendLine("  AND u.is_active = @isActive");
                command.Parameters.Add("@isActive", MySqlDbType.Bool).Value = filter.IsActive.Value;
            }

            sqlBuilder.AppendLine("ORDER BY u.full_name ASC, u.username ASC;");
            command.CommandText = sqlBuilder.ToString();

            List<User> users = [];
            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                users.Add(IdentityDataMapper.ReadSafeUser(reader));
            }

            return (IReadOnlyList<User>)users;
        }, cancellationToken);
    }

    public Task<bool> UsernameExistsAsync(
        string username,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return Task.FromResult(false);
        }

        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => UsernameExistsCoreAsync(connection, null, username, excludeUserId, cancellationToken),
            cancellationToken);
    }

    public Task<bool> UsernameExistsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string username,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return Task.FromResult(false);
        }

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => UsernameExistsCoreAsync(connection, transaction, username, excludeUserId, cancellationToken));
    }

    public Task<bool> EmailExistsAsync(
        string email,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Task.FromResult(false);
        }

        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => EmailExistsCoreAsync(connection, null, email, excludeUserId, cancellationToken),
            cancellationToken);
    }

    public Task<bool> EmailExistsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string email,
        uint? excludeUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Task.FromResult(false);
        }

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => EmailExistsCoreAsync(connection, transaction, email, excludeUserId, cancellationToken));
    }

    public Task<bool> AnyUsersExistAsync(CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => IdentityDataMapper.AnyUsersExistCoreAsync(connection, null, lockForUpdate: false, cancellationToken),
            cancellationToken);
    }

    public Task<int> GetActiveAdministratorCountAsync(CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteAsync(_databaseConnection, async connection =>
        {
            const string sql = """
                SELECT COUNT(*)
                FROM users u
                INNER JOIN roles r ON r.role_id = u.role_id
                WHERE r.role_name = @adminRoleName
                  AND u.is_active = 1
                  AND r.is_active = 1;
                """;

            await using MySqlCommand command = new(sql, connection);
            command.Parameters.Add("@adminRoleName", MySqlDbType.VarChar, 50).Value = SystemRoleNames.Administrator;

            object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return Convert.ToInt32(scalar);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<uint>> GetActiveAdministratorIdsForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(_databaseConnection, connection, async () =>
        {
            const string sql = """
                SELECT u.user_id
                FROM users u
                INNER JOIN roles r ON r.role_id = u.role_id
                WHERE r.role_name = @adminRoleName
                  AND u.is_active = 1
                  AND r.is_active = 1
                FOR UPDATE;
                """;

            await using MySqlCommand command = new(sql, connection, transaction);
            command.Parameters.Add("@adminRoleName", MySqlDbType.VarChar, 50).Value = SystemRoleNames.Administrator;

            List<uint> adminIds = [];
            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                adminIds.Add(reader.GetUInt32("user_id"));
            }

            return (IReadOnlyList<uint>)adminIds;
        });
    }

    public Task<uint> CreateAsync(NewUserRecord newUser, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(newUser);

        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => CreateCoreAsync(connection, null, newUser, cancellationToken),
            cancellationToken);
    }

    public Task<uint> CreateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        NewUserRecord newUser,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(newUser);

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => CreateCoreAsync(connection, transaction, newUser, cancellationToken));
    }

    public Task<bool> UpdateDetailsAsync(
        UpdateUserDetailsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => UpdateDetailsCoreAsync(connection, null, request, cancellationToken),
            cancellationToken);
    }

    public Task<bool> UpdateDetailsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        UpdateUserDetailsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => UpdateDetailsCoreAsync(connection, transaction, request, cancellationToken));
    }

    public Task<bool> UpdateOwnProfileAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        string fullName,
        string? email,
        string? phone,
        CancellationToken cancellationToken = default)
    {
        if (userId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(userId), "User ID must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new ArgumentException("Full name cannot be empty.", nameof(fullName));
        }

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(_databaseConnection, connection, async () =>
        {
            const string sql = """
                UPDATE users
                SET full_name = @fullName,
                    email = @email,
                    phone = @phone
                WHERE user_id = @userId;
                """;

            await using MySqlCommand command = new(sql, connection, transaction);
            command.Parameters.Add("@fullName", MySqlDbType.VarChar, 120).Value = fullName.Trim();

            string? normalizedEmail = RepositoryExecutionHelper.NormalizeOptionalText(email);
            command.Parameters.Add("@email", MySqlDbType.VarChar, 150).Value =
                normalizedEmail is null ? DBNull.Value : normalizedEmail;

            string? normalizedPhone = RepositoryExecutionHelper.NormalizeOptionalText(phone);
            command.Parameters.Add("@phone", MySqlDbType.VarChar, 25).Value =
                normalizedPhone is null ? DBNull.Value : normalizedPhone;

            command.Parameters.Add("@userId", MySqlDbType.UInt32).Value = userId;

            int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return affectedRows == 1;
        });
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

    public Task<bool> SetActiveStatusAsync(
        uint userId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => SetActiveStatusCoreAsync(connection, null, userId, isActive, cancellationToken),
            cancellationToken);
    }

    public Task<bool> SetActiveStatusAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => SetActiveStatusCoreAsync(connection, transaction, userId, isActive, cancellationToken));
    }

    private static async Task<User?> GetByIdCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        bool lockForUpdate,
        CancellationToken cancellationToken)
    {
        string sql = lockForUpdate
            ? $"""
              {IdentityDataMapper.SelectSafeUserColumns}
              WHERE u.user_id = @userId
              LIMIT 1
              FOR UPDATE;
              """
            : $"""
              {IdentityDataMapper.SelectSafeUserColumns}
              WHERE u.user_id = @userId
              LIMIT 1;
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

        return IdentityDataMapper.ReadSafeUser(reader);
    }

    private static async Task<bool> UsernameExistsCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string username,
        uint? excludeUserId,
        CancellationToken cancellationToken)
    {
        string normalizedUsername = username.Trim();

        const string sql = """
            SELECT EXISTS(
                SELECT 1
                FROM users
                WHERE username = @username
                  AND (@excludeUserId IS NULL OR user_id <> @excludeUserId)
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.Add("@username", MySqlDbType.VarChar, 50).Value = normalizedUsername;
        command.Parameters.Add("@excludeUserId", MySqlDbType.UInt32).Value =
            excludeUserId.HasValue ? excludeUserId.Value : DBNull.Value;

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(scalar) == 1;
    }

    private static async Task<bool> EmailExistsCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string email,
        uint? excludeUserId,
        CancellationToken cancellationToken)
    {
        string? normalizedEmail = RepositoryExecutionHelper.NormalizeOptionalText(email);
        if (normalizedEmail is null)
        {
            return false;
        }

        const string sql = """
            SELECT EXISTS(
                SELECT 1
                FROM users
                WHERE email = @email
                  AND (@excludeUserId IS NULL OR user_id <> @excludeUserId)
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.Add("@email", MySqlDbType.VarChar, 150).Value = normalizedEmail;
        command.Parameters.Add("@excludeUserId", MySqlDbType.UInt32).Value =
            excludeUserId.HasValue ? excludeUserId.Value : DBNull.Value;

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(scalar) == 1;
    }

    private static async Task<uint> CreateCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        NewUserRecord newUser,
        CancellationToken cancellationToken)
    {
        if (newUser.RoleId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(newUser), "Role ID must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(newUser.Username))
        {
            throw new ArgumentException("Username cannot be empty.", nameof(newUser));
        }

        if (string.IsNullOrWhiteSpace(newUser.PasswordHash))
        {
            throw new ArgumentException("Password hash cannot be empty.", nameof(newUser));
        }

        if (string.IsNullOrWhiteSpace(newUser.FullName))
        {
            throw new ArgumentException("Full name cannot be empty.", nameof(newUser));
        }

        const string sql = """
            INSERT INTO users (
                role_id,
                username,
                password_hash,
                full_name,
                email,
                phone,
                is_active
            )
            VALUES (
                @roleId,
                @username,
                @passwordHash,
                @fullName,
                @email,
                @phone,
                @isActive
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.Add("@roleId", MySqlDbType.UInt32).Value = newUser.RoleId;
        command.Parameters.Add("@username", MySqlDbType.VarChar, 50).Value = newUser.Username.Trim();
        command.Parameters.Add("@passwordHash", MySqlDbType.VarChar, 255).Value = newUser.PasswordHash;
        command.Parameters.Add("@fullName", MySqlDbType.VarChar, 120).Value = newUser.FullName.Trim();

        string? normalizedEmail = RepositoryExecutionHelper.NormalizeOptionalText(newUser.Email);
        command.Parameters.Add("@email", MySqlDbType.VarChar, 150).Value =
            normalizedEmail is null ? DBNull.Value : normalizedEmail;

        string? normalizedPhone = RepositoryExecutionHelper.NormalizeOptionalText(newUser.Phone);
        command.Parameters.Add("@phone", MySqlDbType.VarChar, 25).Value =
            normalizedPhone is null ? DBNull.Value : normalizedPhone;

        command.Parameters.Add("@isActive", MySqlDbType.Bool).Value = newUser.IsActive;

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToUInt32(command.LastInsertedId);
    }

    private static async Task<bool> UpdateDetailsCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        UpdateUserDetailsRequest request,
        CancellationToken cancellationToken)
    {
        if (request.UserId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "User ID must be greater than zero.");
        }

        if (request.RoleId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Role ID must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(request.Username))
        {
            throw new ArgumentException("Username cannot be empty.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            throw new ArgumentException("Full name cannot be empty.", nameof(request));
        }

        const string sql = """
            UPDATE users
            SET role_id = @roleId,
                username = @username,
                full_name = @fullName,
                email = @email,
                phone = @phone,
                is_active = @isActive
            WHERE user_id = @userId;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.Add("@roleId", MySqlDbType.UInt32).Value = request.RoleId;
        command.Parameters.Add("@username", MySqlDbType.VarChar, 50).Value = request.Username.Trim();
        command.Parameters.Add("@fullName", MySqlDbType.VarChar, 120).Value = request.FullName.Trim();

        string? normalizedEmail = RepositoryExecutionHelper.NormalizeOptionalText(request.Email);
        command.Parameters.Add("@email", MySqlDbType.VarChar, 150).Value =
            normalizedEmail is null ? DBNull.Value : normalizedEmail;

        string? normalizedPhone = RepositoryExecutionHelper.NormalizeOptionalText(request.Phone);
        command.Parameters.Add("@phone", MySqlDbType.VarChar, 25).Value =
            normalizedPhone is null ? DBNull.Value : normalizedPhone;

        command.Parameters.Add("@isActive", MySqlDbType.Bool).Value = request.IsActive;
        command.Parameters.Add("@userId", MySqlDbType.UInt32).Value = request.UserId;

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affectedRows == 1;
    }

    private static async Task<bool> SetActiveStatusCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        if (userId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(userId), "User ID must be greater than zero.");
        }

        const string sql = """
            UPDATE users
            SET is_active = @isActive
            WHERE user_id = @userId;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.Add("@isActive", MySqlDbType.Bool).Value = isActive;
        command.Parameters.Add("@userId", MySqlDbType.UInt32).Value = userId;

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affectedRows == 1;
    }
}
