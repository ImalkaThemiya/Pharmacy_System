using MediCarePharmacy.Data;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Auth;

/// <summary>
/// Shared internal execution and exception-translation helper for Auth and Admin repositories.
/// Ensures connections are disposed and database exceptions never expose credentials or raw SQL.
/// </summary>
internal static class RepositoryExecutionHelper
{
    public static async Task<T> ExecuteAsync<T>(
        DatabaseConnection databaseConnection,
        Func<MySqlConnection, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(databaseConnection);
        ArgumentNullException.ThrowIfNull(operation);

        try
        {
            await using MySqlConnection connection = await databaseConnection
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            return await operation(connection).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw TranslateMySqlException(ex, databaseConnection.Configuration);
        }
    }

    public static async Task ExecuteAsync(
        DatabaseConnection databaseConnection,
        Func<MySqlConnection, Task> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(databaseConnection);
        ArgumentNullException.ThrowIfNull(operation);

        try
        {
            await using MySqlConnection connection = await databaseConnection
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            await operation(connection).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw TranslateMySqlException(ex, databaseConnection.Configuration);
        }
    }

    public static async Task<T> ExecuteOnConnectionAsync<T>(
        DatabaseConnection databaseConnection,
        MySqlConnection connection,
        Func<Task<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(databaseConnection);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(operation);

        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw TranslateMySqlException(ex, databaseConnection.Configuration);
        }
    }

    public static Exception TranslateMySqlException(MySqlException ex, DatabaseConfiguration configuration)
    {
        if (ex.ErrorCode == MySqlErrorCode.UnableToConnectToHost || ex.Number is 2002 or 2003)
        {
            return new InvalidOperationException(
                $"Could not reach MySQL Server at {configuration.Server}:{configuration.Port}. " +
                "Verify that the MySQL Server service is running.",
                ex);
        }

        if (ex.ErrorCode == MySqlErrorCode.AccessDenied || ex.Number == 1045)
        {
            return new InvalidOperationException(
                $"Database authentication failed for MySQL user '{configuration.Username}'. " +
                $"Verify the configured credentials in '{configuration.PasswordEnvironmentVariable}'.",
                ex);
        }

        if (ex.ErrorCode == MySqlErrorCode.UnknownDatabase || ex.Number == 1049)
        {
            return new InvalidOperationException(
                $"Database '{configuration.Database}' does not exist on the configured MySQL server.",
                ex);
        }

        return ex.Number switch
        {
            1062 when ex.Message.Contains("uq_users_username", StringComparison.OrdinalIgnoreCase) =>
                new InvalidOperationException("A user account with this username already exists.", ex),
            1062 when ex.Message.Contains("uq_users_email", StringComparison.OrdinalIgnoreCase) =>
                new InvalidOperationException("A user account with this email address already exists.", ex),
            1062 when ex.Message.Contains("uq_roles_role_name", StringComparison.OrdinalIgnoreCase) =>
                new InvalidOperationException("A role with this name already exists.", ex),
            1062 =>
                new InvalidOperationException("A duplicate record already exists.", ex),
            1451 or 1452 =>
                new InvalidOperationException("The referenced role or user record is invalid or cannot be modified because related records exist.", ex),
            3819 =>
                new InvalidOperationException("One or more field values violate database validation constraints.", ex),
            1205 or 1213 =>
                new InvalidOperationException("The database operation conflicted with another transaction or timed out. Please try again.", ex),
            _ =>
                new InvalidOperationException($"A database error occurred while accessing user or role records (MySQL error {ex.Number}).", ex)
        };
    }

    public static string? NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static string EscapeLikePattern(string value) =>
        value
            .Replace("|", "||", StringComparison.Ordinal)
            .Replace("%", "|%", StringComparison.Ordinal)
            .Replace("_", "|_", StringComparison.Ordinal);
}
