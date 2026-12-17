using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;

namespace MediCarePharmacy.ViewModels.Diagnostics;

/// <summary>
/// Development diagnostic ViewModel for verifying local MySQL connectivity using a SELECT 1 query.
/// </summary>
public sealed class DatabaseConnectionTestViewModel : BaseViewModel
{
    private readonly DatabaseConfiguration _baseConfiguration;
    private readonly AsyncRelayCommand _testConnectionCommand;

    private string _username;
    private string _passwordStatusText = string.Empty;
    private string _statusTitle = "Ready to Test";
    private string _statusMessage = "Click 'Test MySQL Connection' to verify that the application can connect to your local MySQL database.";
    private string _statusState = "Neutral";

    public DatabaseConnectionTestViewModel()
        : this(DatabaseConfiguration.CreateDefault())
    {
    }

    public DatabaseConnectionTestViewModel(DatabaseConfiguration configuration)
    {
        PageTitle = "Database Connection Diagnostics";
        PageSubtitle = "Development diagnostic tool for MySQL connectivity verification";

        _baseConfiguration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _username = _baseConfiguration.Username;
        _testConnectionCommand = new AsyncRelayCommand(TestConnectionAsync, () => !IsBusy);

        RefreshPasswordStatus();
    }

    public string Server => _baseConfiguration.Server;

    public uint Port => _baseConfiguration.Port;

    public string Database => _baseConfiguration.Database;

    public string PasswordEnvironmentVariable => _baseConfiguration.PasswordEnvironmentVariable;

    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value);
    }

    public string PasswordStatusText
    {
        get => _passwordStatusText;
        private set => SetProperty(ref _passwordStatusText, value);
    }

    public string StatusTitle
    {
        get => _statusTitle;
        private set => SetProperty(ref _statusTitle, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>
    /// Represents the current visual status state: "Neutral", "Success", or "Error".
    /// </summary>
    public string StatusState
    {
        get => _statusState;
        private set => SetProperty(ref _statusState, value);
    }

    public ICommand TestConnectionCommand => _testConnectionCommand;

    private async Task TestConnectionAsync()
    {
        IsBusy = true;
        _testConnectionCommand.RaiseCanExecuteChanged();

        StatusTitle = "Testing Connection...";
        StatusMessage = $"Connecting to MySQL database '{Database}' on {Server}:{Port}...";
        StatusState = "Neutral";

        try
        {
            DatabaseConfiguration activeConfiguration = new()
            {
                Server = _baseConfiguration.Server,
                Port = _baseConfiguration.Port,
                Database = _baseConfiguration.Database,
                Username = Username,
                PasswordEnvironmentVariable = _baseConfiguration.PasswordEnvironmentVariable,
                ConnectionTimeoutSeconds = _baseConfiguration.ConnectionTimeoutSeconds
            };

            DatabaseConnection databaseConnection = new(activeConfiguration);
            RefreshPasswordStatus(databaseConnection);

            DatabaseConnectionTestResult result = await databaseConnection.TestConnectionAsync();

            StatusTitle = result.IsSuccess ? "Database connected successfully" : "Connection Failed";
            StatusMessage = string.IsNullOrWhiteSpace(result.Message)
                ? (result.IsSuccess
                    ? "Database connected successfully."
                    : "Unable to connect to MySQL.")
                : result.Message;
            StatusState = result.IsSuccess ? "Success" : "Error";
        }
        finally
        {
            IsBusy = false;
            _testConnectionCommand.RaiseCanExecuteChanged();
        }
    }

    private void RefreshPasswordStatus(DatabaseConnection? databaseConnection = null)
    {
        DatabaseConnection connection = databaseConnection ?? new DatabaseConnection(_baseConfiguration);
        PasswordStatusText = connection.IsPasswordConfigured()
            ? $"Configured via {PasswordEnvironmentVariable}"
            : $"Not detected ({PasswordEnvironmentVariable} is not set)";
    }
}
