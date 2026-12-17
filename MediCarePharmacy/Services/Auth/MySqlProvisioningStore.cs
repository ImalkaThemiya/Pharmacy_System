using System.Data;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;
using MySqlConnector;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// MySQL implementation of <see cref="IProvisioningStore"/> using <see cref="DatabaseConnection"/>,
/// <see cref="MySqlTransaction"/>, and <c>FOR UPDATE</c> row locking on <c>roles</c>.
/// </summary>
internal sealed class MySqlProvisioningStore : IProvisioningStore
{
    private readonly DatabaseConnection _databaseConnection;
    private readonly IAuthRepository _authRepository;
    private readonly IUserRepository _userRepository;
    private readonly IRoleRepository _roleRepository;

    public MySqlProvisioningStore(
        DatabaseConnection databaseConnection,
        IAuthRepository authRepository,
        IUserRepository userRepository,
        IRoleRepository roleRepository)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
        _authRepository = authRepository ?? throw new ArgumentNullException(nameof(authRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _roleRepository = roleRepository ?? throw new ArgumentNullException(nameof(roleRepository));
    }

    public async Task<SystemInitializationCheckResult> CheckInitializationStatusAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using MySqlConnection connection = await _databaseConnection
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            bool tablesExist = await RequiredTablesExistAsync(connection, null, cancellationToken)
                .ConfigureAwait(false);

            if (!tablesExist)
            {
                return new SystemInitializationCheckResult(
                    SystemInitializationStatus.SchemaMissing,
                    "The required 'roles' and 'users' database tables were not found. Run Database/01_create_schema.sql in MySQL Workbench before launching MediCarePharmacy.");
            }

            bool anyUsersExist = await IdentityDataMapper
                .AnyUsersExistCoreAsync(connection, null, lockForUpdate: false, cancellationToken)
                .ConfigureAwait(false);

            if (anyUsersExist)
            {
                return new SystemInitializationCheckResult(
                    SystemInitializationStatus.AlreadyInitialized,
                    "An existing user account was found. First-time administrator setup is no longer required.");
            }

            Role? adminRole = await _roleRepository
                .GetByNameAsync(SystemRoleNames.Administrator, cancellationToken)
                .ConfigureAwait(false);

            if (adminRole is null)
            {
                return new SystemInitializationCheckResult(
                    SystemInitializationStatus.AdministratorRoleMissingOrInactive,
                    "The required 'Administrator' role was not found in the 'roles' table. Run Database/02_seed_data.sql before initializing an administrator account.");
            }

            if (!adminRole.IsActive)
            {
                return new SystemInitializationCheckResult(
                    SystemInitializationStatus.AdministratorRoleMissingOrInactive,
                    "The 'Administrator' role is currently inactive. Activate the Administrator role in the database before running first-time setup.");
            }

            return new SystemInitializationCheckResult(
                SystemInitializationStatus.SetupRequired,
                "No user accounts exist. First-time Administrator setup is required.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException ex)
        {
            return new SystemInitializationCheckResult(
                SystemInitializationStatus.DatabaseUnavailable,
                ex.Message);
        }
        catch (MySqlException ex)
        {
            Exception translated = RepositoryExecutionHelper.TranslateMySqlException(
                ex,
                _databaseConnection.Configuration);

            return new SystemInitializationCheckResult(
                SystemInitializationStatus.DatabaseUnavailable,
                translated.Message);
        }
    }

    public async Task<AdministratorSetupResult> ExecuteAtomicProvisioningAsync(
        Func<IProvisioningTransactionScope, Task<AdministratorSetupResult>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        try
        {
            await using MySqlConnection connection = await _databaseConnection
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            bool tablesExist = await RequiredTablesExistAsync(connection, null, cancellationToken)
                .ConfigureAwait(false);

            if (!tablesExist)
            {
                return AdministratorSetupResult.Failed(
                    SetupFailureReason.SchemaMissing,
                    "Required database tables ('roles', 'users') were not found. Execute Database/01_create_schema.sql first.");
            }

            await using MySqlTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
                .ConfigureAwait(false);

            await using MySqlProvisioningTransactionScope scope = new(
                connection,
                transaction,
                _authRepository,
                _userRepository,
                _roleRepository);

            try
            {
                AdministratorSetupResult result = await work(scope).ConfigureAwait(false);
                if (!result.IsSuccess && !scope.IsCompleted)
                {
                    await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return result;
            }
            catch (OperationCanceledException)
            {
                if (!scope.IsCompleted)
                {
                    await scope.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }

                throw;
            }
            catch
            {
                if (!scope.IsCompleted)
                {
                    await scope.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }

                throw;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException ex)
        {
            return AdministratorSetupResult.Failed(
                ClassifyFailureReason(ex),
                ex.Message);
        }
        catch (MySqlException ex)
        {
            Exception translated = RepositoryExecutionHelper.TranslateMySqlException(
                ex,
                _databaseConnection.Configuration);

            return AdministratorSetupResult.Failed(
                ClassifyFailureReason(translated),
                translated.Message);
        }
        catch (Exception)
        {
            return AdministratorSetupResult.Failed(
                SetupFailureReason.UnexpectedError,
                "An unexpected error occurred while creating the Administrator account. No changes were committed.");
        }
    }

    private static async Task<bool> RequiredTablesExistAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT COUNT(DISTINCT TABLE_NAME)
            FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE()
              AND TABLE_NAME IN ('roles', 'users');
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(scalar) == 2;
    }

    private static SetupFailureReason ClassifyFailureReason(Exception ex)
    {
        if (ex.InnerException is MySqlException mysqlEx)
        {
            if (mysqlEx.ErrorCode is MySqlErrorCode.UnableToConnectToHost
                    or MySqlErrorCode.AccessDenied
                    or MySqlErrorCode.UnknownDatabase
                || mysqlEx.Number is 2002 or 2003 or 1045 or 1049)
            {
                return SetupFailureReason.DatabaseUnavailable;
            }

            if (mysqlEx.Number == 1062)
            {
                return SetupFailureReason.AlreadyInitialized;
            }
        }

        if (ex.Message.Contains("MEDICARE_DB_PASSWORD", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("MySQL", StringComparison.OrdinalIgnoreCase))
        {
            return SetupFailureReason.DatabaseUnavailable;
        }

        return SetupFailureReason.UnexpectedError;
    }

    private sealed class MySqlProvisioningTransactionScope : IProvisioningTransactionScope
    {
        private readonly MySqlConnection _connection;
        private readonly MySqlTransaction _transaction;
        private readonly IAuthRepository _authRepository;
        private readonly IUserRepository _userRepository;
        private readonly IRoleRepository _roleRepository;

        public MySqlProvisioningTransactionScope(
            MySqlConnection connection,
            MySqlTransaction transaction,
            IAuthRepository authRepository,
            IUserRepository userRepository,
            IRoleRepository roleRepository)
        {
            _connection = connection;
            _transaction = transaction;
            _authRepository = authRepository;
            _userRepository = userRepository;
            _roleRepository = roleRepository;
        }

        public bool IsCompleted { get; private set; }

        public Task<Role?> LockAdministratorRoleAsync(CancellationToken cancellationToken = default) =>
            _roleRepository.GetSystemRoleForUpdateAsync(
                _connection,
                _transaction,
                SystemRole.Administrator,
                cancellationToken);

        public Task<bool> AnyUsersExistAsync(CancellationToken cancellationToken = default) =>
            _authRepository.AnyUsersExistForUpdateAsync(_connection, _transaction, cancellationToken);

        public Task<uint> CreateAdministratorAsync(NewUserRecord record, CancellationToken cancellationToken = default) =>
            _userRepository.CreateAsync(_connection, _transaction, record, cancellationToken);

        public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
            _userRepository.GetByIdAsync(_connection, _transaction, userId, cancellationToken);

        public async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            if (IsCompleted)
            {
                return;
            }

            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            IsCompleted = true;
        }

        public async Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            if (IsCompleted)
            {
                return;
            }

            await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            IsCompleted = true;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
