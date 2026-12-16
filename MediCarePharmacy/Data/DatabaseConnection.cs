using MySqlConnector;

namespace MediCarePharmacy.Data;

/// <summary>
/// Reusable MySQL connection provider backed by <see cref="MySqlConnector"/>.
/// Callers should dispose connections using <c>using</c> or <c>await using</c>.
/// </summary>
public sealed class DatabaseConnection
{
    public DatabaseConnection()
        : this(DatabaseConfiguration.CreateDefault())
    {
    }

    public DatabaseConnection(DatabaseConfiguration configuration)
    {
        Configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    public DatabaseConfiguration Configuration { get; }

    /// <summary>
    /// Indicates whether the configured password environment variable is currently available.
    /// </summary>
    public bool IsPasswordConfigured()
    {
        string? password = DatabaseConfiguration.ResolveEnvironmentVariable(Configuration.PasswordEnvironmentVariable);
        return !string.IsNullOrEmpty(password);
    }

    /// <summary>
    /// Builds a new unopened <see cref="MySqlConnection"/> using the active configuration and environment password.
    /// </summary>
    public MySqlConnection CreateConnection()
    {
        string connectionString = BuildConnectionString();
        return new MySqlConnection(connectionString);
    }

    /// <summary>
    /// Creates and asynchronously opens a <see cref="MySqlConnection"/>.
    /// Disposes the connection automatically if opening fails.
    /// </summary>
    public async Task<MySqlConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        MySqlConnection connection = CreateConnection();

        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Tests connectivity to the configured MySQL server and database by opening a connection
    /// and executing a lightweight <c>SELECT 1</c> verification query.
    /// </summary>
    public async Task<DatabaseConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using MySqlConnection connection = CreateConnection();
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using MySqlCommand command = new("SELECT 1;", connection);
            object? queryResult = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);

            if (queryResult is null || Convert.ToInt32(queryResult) != 1)
            {
                return new DatabaseConnectionTestResult(
                    IsSuccess: false,
                    Message: "Connected to MySQL, but the verification query (SELECT 1) returned an unexpected result.");
            }

            string serverVersion = connection.ServerVersion;
            return new DatabaseConnectionTestResult(
                IsSuccess: true,
                Message: $"Database connected successfully. Verified '{Configuration.Database}' on {Configuration.Server}:{Configuration.Port} using SELECT 1 (MySQL {serverVersion}).",
                ServerVersion: serverVersion);
        }
        catch (InvalidOperationException ex)
        {
            return new DatabaseConnectionTestResult(
                IsSuccess: false,
                Message: ex.Message);
        }
        catch (MySqlException ex)
        {
            return new DatabaseConnectionTestResult(
                IsSuccess: false,
                Message: FormatMySqlExceptionMessage(ex));
        }
        catch (OperationCanceledException)
        {
            return new DatabaseConnectionTestResult(
                IsSuccess: false,
                Message: "The database connection test was canceled.");
        }
        catch (Exception ex)
        {
            return new DatabaseConnectionTestResult(
                IsSuccess: false,
                Message: $"Unexpected error while connecting to MySQL: {ex.Message}");
        }
    }

    private string BuildConnectionString()
    {
        if (string.IsNullOrWhiteSpace(Configuration.Server))
        {
            throw new InvalidOperationException("Database server name cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(Configuration.Database))
        {
            throw new InvalidOperationException("Database name cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(Configuration.Username))
        {
            throw new InvalidOperationException("Database username cannot be empty.");
        }

        string? password = DatabaseConfiguration.ResolveEnvironmentVariable(Configuration.PasswordEnvironmentVariable);
        if (string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException(
                $"Environment variable '{Configuration.PasswordEnvironmentVariable}' is not set. " +
                "Configure your MySQL password in this environment variable and retry.");
        }

        MySqlConnectionStringBuilder builder = new()
        {
            Server = Configuration.Server.Trim(),
            Port = Configuration.Port,
            Database = Configuration.Database.Trim(),
            UserID = Configuration.Username.Trim(),
            Password = password,
            ConnectionTimeout = Configuration.ConnectionTimeoutSeconds
        };

        return builder.ConnectionString;
    }

    private string FormatMySqlExceptionMessage(MySqlException ex)
    {
        return ex.ErrorCode switch
        {
            MySqlErrorCode.UnableToConnectToHost =>
                $"Could not reach MySQL Server at {Configuration.Server}:{Configuration.Port}. " +
                "Ensure the MySQL Server service is running and accepting connections on port 3306.",

            MySqlErrorCode.AccessDenied =>
                $"Authentication failed for MySQL user '{Configuration.Username}'. " +
                $"Verify the username and the value stored in '{Configuration.PasswordEnvironmentVariable}'.",

            MySqlErrorCode.UnknownDatabase =>
                $"Connected to MySQL Server, but database '{Configuration.Database}' does not exist yet. " +
                $"Create the '{Configuration.Database}' schema in MySQL Workbench and retry.",

            _ =>
                $"MySQL connection failed ({ex.ErrorCode}): {ex.Message}"
        };
    }
}
