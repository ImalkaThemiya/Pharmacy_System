namespace MediCarePharmacy.Data;

/// <summary>
/// Holds non-sensitive MySQL connection settings.
/// The database password is never stored here; it is resolved at runtime from an environment variable.
/// </summary>
public sealed class DatabaseConfiguration
{
    public const string DefaultServer = "localhost";
    public const uint DefaultPort = 3306;
    public const string DefaultDatabase = "medicare_pharmacy";
    public const string DefaultUsername = "root";
    public const string DefaultPasswordEnvironmentVariable = "MEDICARE_DB_PASSWORD";
    public const string UsernameEnvironmentVariable = "MEDICARE_DB_USER";
    public const uint DefaultConnectionTimeoutSeconds = 5;

    public string Server { get; init; } = DefaultServer;

    public uint Port { get; init; } = DefaultPort;

    public string Database { get; init; } = DefaultDatabase;

    public string Username { get; init; } = DefaultUsername;

    public string PasswordEnvironmentVariable { get; init; } = DefaultPasswordEnvironmentVariable;

    public uint ConnectionTimeoutSeconds { get; init; } = DefaultConnectionTimeoutSeconds;

    /// <summary>
    /// Creates the default local configuration, allowing an optional username override via MEDICARE_DB_USER.
    /// </summary>
    public static DatabaseConfiguration CreateDefault()
    {
        string? configuredUser = ResolveEnvironmentVariable(UsernameEnvironmentVariable);

        return new DatabaseConfiguration
        {
            Server = DefaultServer,
            Port = DefaultPort,
            Database = DefaultDatabase,
            Username = string.IsNullOrWhiteSpace(configuredUser) ? DefaultUsername : configuredUser.Trim(),
            PasswordEnvironmentVariable = DefaultPasswordEnvironmentVariable,
            ConnectionTimeoutSeconds = DefaultConnectionTimeoutSeconds
        };
    }

    /// <summary>
    /// Reads an environment variable from the current process first, then falls back to User and Machine scopes on Windows.
    /// </summary>
    internal static string? ResolveEnvironmentVariable(string variableName)
    {
        if (string.IsNullOrWhiteSpace(variableName))
        {
            return null;
        }

        string? value = Environment.GetEnvironmentVariable(variableName, EnvironmentVariableTarget.Process);
        if (!string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (OperatingSystem.IsWindows())
        {
            value = Environment.GetEnvironmentVariable(variableName, EnvironmentVariableTarget.User);
            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }

            value = Environment.GetEnvironmentVariable(variableName, EnvironmentVariableTarget.Machine);
            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }
        }

        return null;
    }
}
