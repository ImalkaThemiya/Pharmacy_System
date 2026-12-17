using System.Data;
using MediCarePharmacy.Models;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Auth;

/// <summary>
/// Shared internal data reader mappers and common parameterized SQL commands for users and roles.
/// </summary>
internal static class IdentityDataMapper
{
    public const string SelectSafeUserColumns = """
        SELECT
            u.user_id,
            u.role_id,
            r.role_name,
            r.is_active AS role_is_active,
            u.username,
            u.full_name,
            u.email,
            u.phone,
            u.is_active,
            u.last_login_at,
            u.created_at,
            u.updated_at
        FROM users u
        INNER JOIN roles r ON r.role_id = u.role_id
        """;

    public const string SelectRoleColumns = """
        SELECT
            role_id,
            role_name,
            description,
            is_active,
            created_at,
            updated_at
        FROM roles
        """;

    public static Role ReadRole(MySqlDataReader reader)
    {
        return new Role
        {
            RoleId = reader.GetUInt32("role_id"),
            RoleName = reader.GetString("role_name"),
            Description = reader.GetString("description"),
            IsActive = reader.GetBoolean("is_active"),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }

    public static User ReadSafeUser(MySqlDataReader reader)
    {
        int emailOrdinal = reader.GetOrdinal("email");
        int phoneOrdinal = reader.GetOrdinal("phone");
        int lastLoginOrdinal = reader.GetOrdinal("last_login_at");

        return new User
        {
            UserId = reader.GetUInt32("user_id"),
            RoleId = reader.GetUInt32("role_id"),
            RoleName = reader.GetString("role_name"),
            IsRoleActive = reader.GetBoolean("role_is_active"),
            Username = reader.GetString("username"),
            FullName = reader.GetString("full_name"),
            Email = reader.IsDBNull(emailOrdinal) ? null : reader.GetString(emailOrdinal),
            Phone = reader.IsDBNull(phoneOrdinal) ? null : reader.GetString(phoneOrdinal),
            IsActive = reader.GetBoolean("is_active"),
            LastLoginAt = reader.IsDBNull(lastLoginOrdinal) ? null : reader.GetDateTime(lastLoginOrdinal),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }

    public static UserAuthRecord ReadUserAuthRecord(MySqlDataReader reader)
    {
        int emailOrdinal = reader.GetOrdinal("email");
        int phoneOrdinal = reader.GetOrdinal("phone");
        int lastLoginOrdinal = reader.GetOrdinal("last_login_at");

        return new UserAuthRecord
        {
            UserId = reader.GetUInt32("user_id"),
            RoleId = reader.GetUInt32("role_id"),
            RoleName = reader.GetString("role_name"),
            IsRoleActive = reader.GetBoolean("role_is_active"),
            Username = reader.GetString("username"),
            PasswordHash = reader.GetString("password_hash"),
            FullName = reader.GetString("full_name"),
            Email = reader.IsDBNull(emailOrdinal) ? null : reader.GetString(emailOrdinal),
            Phone = reader.IsDBNull(phoneOrdinal) ? null : reader.GetString(phoneOrdinal),
            IsActive = reader.GetBoolean("is_active"),
            LastLoginAt = reader.IsDBNull(lastLoginOrdinal) ? null : reader.GetDateTime(lastLoginOrdinal),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }

    public static async Task<bool> AnyUsersExistCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        bool lockForUpdate,
        CancellationToken cancellationToken)
    {
        string sql = lockForUpdate
            ? "SELECT user_id FROM users LIMIT 1 FOR UPDATE;"
            : "SELECT EXISTS(SELECT 1 FROM users);";

        await using MySqlCommand command = new(sql, connection, transaction);

        if (lockForUpdate)
        {
            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(scalar) == 1;
    }

    public static async Task<bool> UpdatePasswordHashCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint userId,
        string newPasswordHash,
        CancellationToken cancellationToken)
    {
        if (userId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(userId), "User ID must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(newPasswordHash))
        {
            throw new ArgumentException("Password hash cannot be empty.", nameof(newPasswordHash));
        }

        const string sql = """
            UPDATE users
            SET password_hash = @passwordHash
            WHERE user_id = @userId;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.Add("@passwordHash", MySqlDbType.VarChar, 255).Value = newPasswordHash;
        command.Parameters.Add("@userId", MySqlDbType.UInt32).Value = userId;

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affectedRows == 1;
    }
}
