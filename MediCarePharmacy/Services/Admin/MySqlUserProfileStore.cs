using System.Data;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;
using MySqlConnector;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// MySQL-backed <see cref="IUserProfileStore"/> using <c>RepeatableRead</c> transactions
/// and <c>FOR UPDATE</c> locking for personal profile and conditional password updates.
/// </summary>
internal sealed class MySqlUserProfileStore : IUserProfileStore
{
    private readonly DatabaseConnection _databaseConnection;
    private readonly IUserRepository _userRepository;
    private readonly IAuthRepository _authRepository;

    public MySqlUserProfileStore(
        DatabaseConnection databaseConnection,
        IUserRepository userRepository,
        IAuthRepository authRepository)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _authRepository = authRepository ?? throw new ArgumentNullException(nameof(authRepository));
    }

    public Task<User?> GetUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
        _userRepository.GetByIdAsync(userId, cancellationToken);

    public async Task<UserOperationResult> ExecuteProfileTransactionAsync(
        Func<IUserProfileTransactionScope, Task<UserOperationResult>> work,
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

            await using ProfileScope scope = new(connection, transaction, _userRepository, _authRepository);

            try
            {
                UserOperationResult result = await work(scope).ConfigureAwait(false);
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
            return ClassifyProfileException(ex);
        }
        catch (MySqlException ex)
        {
            Exception translated = RepositoryExecutionHelper.TranslateMySqlException(
                ex,
                _databaseConnection.Configuration);
            return ClassifyProfileException(translated);
        }
        catch (Exception)
        {
            return UserOperationResult.Failed(
                UserOperationFailureReason.UnexpectedError,
                "Unable to save your profile right now. Please try again.");
        }
    }

    public async Task<PasswordOperationResult> ExecutePasswordTransactionAsync(
        Func<IUserProfileTransactionScope, Task<PasswordOperationResult>> work,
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

            await using ProfileScope scope = new(connection, transaction, _userRepository, _authRepository);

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
                "Unable to update password due to a system or database error.");
        }
    }

    private static UserOperationResult ClassifyProfileException(Exception ex)
    {
        if (ex.InnerException is MySqlException mysqlEx && mysqlEx.Number == 1062)
        {
            if (mysqlEx.Message.Contains("uq_users_email", StringComparison.OrdinalIgnoreCase))
            {
                return UserOperationResult.Failed(
                    UserOperationFailureReason.DuplicateEmail,
                    "Another account is already using this email address.",
                    new Dictionary<string, string> { ["Email"] = "This email address is already registered." });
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

    private sealed class ProfileScope : IUserProfileTransactionScope
    {
        private readonly MySqlConnection _connection;
        private readonly MySqlTransaction _transaction;
        private readonly IUserRepository _userRepository;
        private readonly IAuthRepository _authRepository;

        public ProfileScope(
            MySqlConnection connection,
            MySqlTransaction transaction,
            IUserRepository userRepository,
            IAuthRepository authRepository)
        {
            _connection = connection;
            _transaction = transaction;
            _userRepository = userRepository;
            _authRepository = authRepository;
        }

        public bool IsCompleted { get; private set; }

        public Task<User?> LockUserByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
            _userRepository.GetByIdForUpdateAsync(_connection, _transaction, userId, cancellationToken);

        public Task<UserAuthRecord?> LockAuthRecordByIdAsync(uint userId, CancellationToken cancellationToken = default) =>
            _authRepository.GetAuthRecordByIdForUpdateAsync(_connection, _transaction, userId, cancellationToken);

        public Task<bool> EmailExistsAsync(
            string email,
            uint excludeUserId,
            CancellationToken cancellationToken = default) =>
            _userRepository.EmailExistsAsync(_connection, _transaction, email, excludeUserId, cancellationToken);

        public Task<bool> UpdateOwnProfileAsync(
            uint userId,
            string fullName,
            string? email,
            string? phone,
            CancellationToken cancellationToken = default) =>
            _userRepository.UpdateOwnProfileAsync(_connection, _transaction, userId, fullName, email, phone, cancellationToken);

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
