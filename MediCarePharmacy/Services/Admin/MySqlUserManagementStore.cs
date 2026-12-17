using System.Data;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;
using MySqlConnector;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// MySQL-backed <see cref="IUserManagementStore"/> enforcing transaction isolation
/// and <c>FOR UPDATE</c> row locking for concurrent user/administrator safety.
/// </summary>
internal sealed class MySqlUserManagementStore : IUserManagementStore
{
    private readonly DatabaseConnection _databaseConnection;
    private readonly IUserRepository _userRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IAuthRepository _authRepository;

    public MySqlUserManagementStore(
        DatabaseConnection databaseConnection,
        IUserRepository userRepository,
        IRoleRepository roleRepository,
        IAuthRepository? authRepository = null)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _roleRepository = roleRepository ?? throw new ArgumentNullException(nameof(roleRepository));
        _authRepository = authRepository ?? new AuthRepository(_databaseConnection);
    }

    public Task<IReadOnlyList<User>> SearchUsersAsync(
        UserSearchFilter filter,
        CancellationToken cancellationToken = default) =>
        _userRepository.SearchAsync(filter, cancellationToken);

    public Task<IReadOnlyList<Role>> GetActiveRolesAsync(CancellationToken cancellationToken = default) =>
        _roleRepository.GetActiveAsync(cancellationToken);

    public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
        _userRepository.GetByIdAsync(userId, cancellationToken);

    public async Task<UserOperationResult> ExecuteAtomicOperationAsync(
        Func<IUserManagementTransactionScope, Task<UserOperationResult>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        try
        {
            await using MySqlConnection connection = await _databaseConnection
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            await using MySqlTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
                .ConfigureAwait(false);

            await using MySqlTransactionScope scope = new(
                connection,
                transaction,
                _userRepository,
                _roleRepository,
                _authRepository);

            try
            {
                UserOperationResult result = await work(scope).ConfigureAwait(false);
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
            return ClassifyException(ex);
        }
        catch (MySqlException ex)
        {
            Exception translated = RepositoryExecutionHelper.TranslateMySqlException(
                ex,
                _databaseConnection.Configuration);
            return ClassifyException(translated);
        }
        catch (Exception)
        {
            return UserOperationResult.Failed(
                UserOperationFailureReason.UnexpectedError,
                "An unexpected error occurred while saving user changes. No modifications were committed.");
        }
    }

    public async Task<PasswordOperationResult> ExecutePasswordResetOperationAsync(
        Func<IUserManagementTransactionScope, Task<PasswordOperationResult>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        try
        {
            await using MySqlConnection connection = await _databaseConnection
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            await using MySqlTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
                .ConfigureAwait(false);

            await using MySqlTransactionScope scope = new(
                connection,
                transaction,
                _userRepository,
                _roleRepository,
                _authRepository);

            try
            {
                PasswordOperationResult result = await work(scope).ConfigureAwait(false);
                if (!result.IsSuccess && !scope.IsCompleted)
                {
                    await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return result;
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
            return PasswordOperationResult.Failed(
                ex.Message.Contains("MySQL", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("MEDICARE_DB_PASSWORD", StringComparison.OrdinalIgnoreCase)
                    ? PasswordOperationFailureReason.DatabaseUnavailable
                    : PasswordOperationFailureReason.UnexpectedError,
                ex.Message);
        }
        catch (MySqlException ex)
        {
            Exception translated = RepositoryExecutionHelper.TranslateMySqlException(
                ex,
                _databaseConnection.Configuration);
            return PasswordOperationResult.Failed(
                PasswordOperationFailureReason.DatabaseUnavailable,
                translated.Message);
        }
        catch (Exception)
        {
            return PasswordOperationResult.Failed(
                PasswordOperationFailureReason.UnexpectedError,
                "Unable to reset user password due to a system or database error.");
        }
    }

    private static UserOperationResult ClassifyException(Exception ex)
    {
        if (ex.InnerException is MySqlException mysqlEx)
        {
            if (mysqlEx.Number == 1062)
            {
                if (mysqlEx.Message.Contains("uq_users_username", StringComparison.OrdinalIgnoreCase))
                {
                    return UserOperationResult.Failed(
                        UserOperationFailureReason.DuplicateUsername,
                        "A user account with this username already exists.",
                        new Dictionary<string, string> { ["Username"] = "This username is already taken." });
                }

                if (mysqlEx.Message.Contains("uq_users_email", StringComparison.OrdinalIgnoreCase))
                {
                    return UserOperationResult.Failed(
                        UserOperationFailureReason.DuplicateEmail,
                        "A user account with this email address already exists.",
                        new Dictionary<string, string> { ["Email"] = "This email address is already registered." });
                }
            }

            if (mysqlEx.ErrorCode is MySqlErrorCode.UnableToConnectToHost
                    or MySqlErrorCode.AccessDenied
                    or MySqlErrorCode.UnknownDatabase
                || mysqlEx.Number is 2002 or 2003 or 1045 or 1049)
            {
                return UserOperationResult.Failed(
                    UserOperationFailureReason.DatabaseUnavailable,
                    ex.Message);
            }
        }

        if (ex.Message.Contains("MySQL", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("MEDICARE_DB_PASSWORD", StringComparison.OrdinalIgnoreCase))
        {
            return UserOperationResult.Failed(
                UserOperationFailureReason.DatabaseUnavailable,
                ex.Message);
        }

        return UserOperationResult.Failed(
            UserOperationFailureReason.UnexpectedError,
            ex.Message);
    }

    private sealed class MySqlTransactionScope : IUserManagementTransactionScope
    {
        private readonly MySqlConnection _connection;
        private readonly MySqlTransaction _transaction;
        private readonly IUserRepository _userRepository;
        private readonly IRoleRepository _roleRepository;
        private readonly IAuthRepository _authRepository;

        public MySqlTransactionScope(
            MySqlConnection connection,
            MySqlTransaction transaction,
            IUserRepository userRepository,
            IRoleRepository roleRepository,
            IAuthRepository authRepository)
        {
            _connection = connection;
            _transaction = transaction;
            _userRepository = userRepository;
            _roleRepository = roleRepository;
            _authRepository = authRepository;
        }

        public bool IsCompleted { get; private set; }

        public Task<IReadOnlyList<uint>> LockActiveAdministratorIdsAsync(CancellationToken cancellationToken = default) =>
            _userRepository.GetActiveAdministratorIdsForUpdateAsync(_connection, _transaction, cancellationToken);

        public Task<User?> LockUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
            _userRepository.GetByIdForUpdateAsync(_connection, _transaction, userId, cancellationToken);

        public Task<Role?> LockRoleByIdAsync(uint roleId, CancellationToken cancellationToken = default) =>
            _roleRepository.GetByIdForUpdateAsync(_connection, _transaction, roleId, cancellationToken);

        public Task<bool> UsernameExistsAsync(
            string username,
            uint? excludeUserId = null,
            CancellationToken cancellationToken = default) =>
            _userRepository.UsernameExistsAsync(_connection, _transaction, username, excludeUserId, cancellationToken);

        public Task<bool> EmailExistsAsync(
            string email,
            uint? excludeUserId = null,
            CancellationToken cancellationToken = default) =>
            _userRepository.EmailExistsAsync(_connection, _transaction, email, excludeUserId, cancellationToken);

        public Task<uint> CreateUserAsync(NewUserRecord record, CancellationToken cancellationToken = default) =>
            _userRepository.CreateAsync(_connection, _transaction, record, cancellationToken);

        public Task<bool> UpdateUserDetailsAsync(UpdateUserDetailsRequest request, CancellationToken cancellationToken = default) =>
            _userRepository.UpdateDetailsAsync(_connection, _transaction, request, cancellationToken);

        public Task<bool> SetActiveStatusAsync(uint userId, bool isActive, CancellationToken cancellationToken = default) =>
            _userRepository.SetActiveStatusAsync(_connection, _transaction, userId, isActive, cancellationToken);

        public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
            _userRepository.GetByIdAsync(_connection, _transaction, userId, cancellationToken);

        public Task<UserAuthRecord?> LockAuthRecordByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
            _authRepository.GetAuthRecordByIdForUpdateAsync(_connection, _transaction, userId, cancellationToken);

        public Task<bool> UpdatePasswordHashIfMatchesAsync(
            uint userId,
            string expectedCurrentHash,
            string newPasswordHash,
            CancellationToken cancellationToken = default) =>
            _authRepository.UpdatePasswordHashIfMatchesAsync(
                _connection,
                _transaction,
                userId,
                expectedCurrentHash,
                newPasswordHash,
                cancellationToken);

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
