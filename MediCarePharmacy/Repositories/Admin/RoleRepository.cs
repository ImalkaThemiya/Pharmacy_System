using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Auth;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Admin;

/// <summary>
/// MySQL implementation of <see cref="IRoleRepository"/> backed by <see cref="DatabaseConnection"/>.
/// </summary>
internal sealed class RoleRepository : IRoleRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public RoleRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public Task<IReadOnlyList<Role>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteAsync(_databaseConnection, async connection =>
        {
            const string sql = $"""
                {IdentityDataMapper.SelectRoleColumns}
                ORDER BY role_id ASC;
                """;

            await using MySqlCommand command = new(sql, connection);
            return await ReadRoleListAsync(command, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<Role>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return RepositoryExecutionHelper.ExecuteAsync(_databaseConnection, async connection =>
        {
            const string sql = $"""
                {IdentityDataMapper.SelectRoleColumns}
                WHERE is_active = 1
                ORDER BY role_id ASC;
                """;

            await using MySqlCommand command = new(sql, connection);
            return await ReadRoleListAsync(command, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<Role?> GetByIdAsync(uint roleId, CancellationToken cancellationToken = default)
    {
        if (roleId == 0)
        {
            return Task.FromResult<Role?>(null);
        }

        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => GetByIdCoreAsync(connection, null, roleId, lockForUpdate: false, cancellationToken),
            cancellationToken);
    }

    public Task<Role?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint roleId,
        CancellationToken cancellationToken = default)
    {
        if (roleId == 0)
        {
            return Task.FromResult<Role?>(null);
        }

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => GetByIdCoreAsync(connection, transaction, roleId, lockForUpdate: true, cancellationToken));
    }

    private static async Task<Role?> GetByIdCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint roleId,
        bool lockForUpdate,
        CancellationToken cancellationToken)
    {
        string sql = lockForUpdate
            ? $"""
              {IdentityDataMapper.SelectRoleColumns}
              WHERE role_id = @roleId
              LIMIT 1
              FOR UPDATE;
              """
            : $"""
              {IdentityDataMapper.SelectRoleColumns}
              WHERE role_id = @roleId
              LIMIT 1;
              """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.Add("@roleId", MySqlDbType.UInt32).Value = roleId;

        return await ReadSingleRoleAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public Task<Role?> GetByNameAsync(string roleName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roleName))
        {
            return Task.FromResult<Role?>(null);
        }

        string normalizedName = roleName.Trim();

        return RepositoryExecutionHelper.ExecuteAsync(
            _databaseConnection,
            connection => GetByNameCoreAsync(connection, null, normalizedName, lockForUpdate: false, cancellationToken),
            cancellationToken);
    }

    public async Task<Role> GetSystemRoleAsync(SystemRole systemRole, CancellationToken cancellationToken = default)
    {
        string roleName = SystemRoleNames.ToRoleName(systemRole);
        Role? role = await GetByNameAsync(roleName, cancellationToken).ConfigureAwait(false);

        return role ?? throw new InvalidOperationException(
            $"Required system role '{roleName}' was not found in the 'roles' table. Run the database seed script first.");
    }

    public Task<Role> GetSystemRoleAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        SystemRole systemRole,
        CancellationToken cancellationToken = default)
    {
        string roleName = SystemRoleNames.ToRoleName(systemRole);

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(_databaseConnection, connection, async () =>
        {
            Role? role = await GetByNameCoreAsync(connection, transaction, roleName, lockForUpdate: false, cancellationToken)
                .ConfigureAwait(false);

            return role ?? throw new InvalidOperationException(
                $"Required system role '{roleName}' was not found in the 'roles' table. Run the database seed script first.");
        });
    }

    public Task<Role?> GetSystemRoleForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        SystemRole systemRole,
        CancellationToken cancellationToken = default)
    {
        string roleName = SystemRoleNames.ToRoleName(systemRole);

        return RepositoryExecutionHelper.ExecuteOnConnectionAsync(
            _databaseConnection,
            connection,
            () => GetByNameCoreAsync(connection, transaction, roleName, lockForUpdate: true, cancellationToken));
    }

    private static async Task<Role?> GetByNameCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string roleName,
        bool lockForUpdate = false,
        CancellationToken cancellationToken = default)
    {
        string sql = lockForUpdate
            ? $"""
              {IdentityDataMapper.SelectRoleColumns}
              WHERE role_name = @roleName
              LIMIT 1
              FOR UPDATE;
              """
            : $"""
              {IdentityDataMapper.SelectRoleColumns}
              WHERE role_name = @roleName
              LIMIT 1;
              """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.Add("@roleName", MySqlDbType.VarChar, 50).Value = roleName;

        return await ReadSingleRoleAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<Role>> ReadRoleListAsync(
        MySqlCommand command,
        CancellationToken cancellationToken)
    {
        List<Role> roles = [];

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            roles.Add(IdentityDataMapper.ReadRole(reader));
        }

        return roles;
    }

    private static async Task<Role?> ReadSingleRoleAsync(
        MySqlCommand command,
        CancellationToken cancellationToken)
    {
        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return IdentityDataMapper.ReadRole(reader);
    }
}
