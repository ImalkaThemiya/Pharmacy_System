using System.Reflection;
using System.Windows;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Views.Diagnostics;
using Microsoft.Win32;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// ViewModel for the Administrator-only Application Settings screen covering
/// General Preferences, Pharmacy Information, Security Settings, Database Diagnostics, and About.
/// </summary>
public sealed class SettingsViewModel : BaseViewModel, IUnsavedChangesAware
{
    private readonly ISettingsService _settingsService;
    private readonly ISessionService _sessionService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IUserDialogService _userDialogService;
    private readonly IDialogService _dialogService;
    private readonly DatabaseConnection _databaseConnection;

    private readonly AsyncRelayCommand _saveSettingsCommand;
    private readonly AsyncRelayCommand _resetDefaultsCommand;
    private readonly RelayCommand _browseExportFolderCommand;
    private readonly RelayCommand _changePasswordCommand;
    private readonly AsyncRelayCommand _openDatabaseDiagnosticsCommand;
    private readonly AsyncRelayCommand _checkDatabaseStatusCommand;

    private ApplicationSettings _baselineSettings = ApplicationSettings.CreateDefault();
    private string _selectedDateFormat = SupportedDateFormats.IsoDate;
    private string _defaultExportDirectory = ApplicationSettings.GetDefaultExportDirectoryPath();
    private bool _showDashboardOperationalTips = true;

    private string _pharmacyName = "MediCarePharmacy";
    private string _pharmacyAddress = string.Empty;
    private string _pharmacyPhone = string.Empty;
    private string _pharmacyEmail = string.Empty;
    private int _inactivityTimeoutMinutes = ApplicationSettings.DefaultInactivityTimeoutMinutes;

    private string _dateFormatError = string.Empty;
    private string _exportDirectoryError = string.Empty;
    private string _pharmacyNameError = string.Empty;
    private string _pharmacyAddressError = string.Empty;
    private string _pharmacyPhoneError = string.Empty;
    private string _pharmacyEmailError = string.Empty;
    private string _inactivityTimeoutError = string.Empty;

    private string _bannerMessage = string.Empty;
    private bool _isErrorBanner;
    private bool _isSuccessBanner;
    private bool _hasSubmittedOnce;
    private bool _hasUnsavedChanges;

    private string _databaseStatusLabel = "Not Checked";
    private string _databaseStatusBadge = "Neutral";
    private string _databaseStatusSummary = "Click 'Test MySQL Connection' or 'Refresh Status' to verify database connectivity.";

    public SettingsViewModel()
        : this(
            SettingsService.Shared,
            SessionService.Shared,
            AuthorizationService.Shared,
            new UserDialogService(),
            new DialogService(),
            new DatabaseConnection())
    {
    }

    public SettingsViewModel(
        ISettingsService settingsService,
        ISessionService sessionService,
        IAuthorizationService authorizationService,
        IUserDialogService userDialogService,
        IDialogService dialogService,
        DatabaseConnection databaseConnection)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _userDialogService = userDialogService ?? throw new ArgumentNullException(nameof(userDialogService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));

        PageTitle = "Settings";
        PageSubtitle = "Workstation preferences, pharmacy information, session security, and database diagnostics";

        _saveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync, () => CanManageSettings && !IsBusy);
        _resetDefaultsCommand = new AsyncRelayCommand(ResetToDefaultsAsync, () => CanManageSettings && !IsBusy);
        _browseExportFolderCommand = new RelayCommand(BrowseExportFolder, () => CanManageSettings && !IsBusy);
        _changePasswordCommand = new RelayCommand(OpenChangePassword, () => _authorizationService.HasPermission(Permission.ManageOwnProfile) && !IsBusy);
        _openDatabaseDiagnosticsCommand = new AsyncRelayCommand(OpenDatabaseDiagnosticsAsync, () => CanManageSettings && !IsBusy);
        _checkDatabaseStatusCommand = new AsyncRelayCommand(CheckDatabaseStatusAsync, () => CanManageSettings && !IsBusy);

        ApplySettingsToFields(_settingsService.CurrentSettings);
    }

    public bool CanManageSettings => _authorizationService.HasPermission(Permission.ManageApplicationSettings);

    public IReadOnlyList<string> AvailableDateFormats => SupportedDateFormats.All;

    public IReadOnlyList<int> AllowedTimeoutPresets { get; } = [5, 10, 15, 20, 25, 30];

    public string SettingsStorageLocation => _settingsService.SettingsFilePath;

    // General Preferences (Fixed Currency & Language)
    public string FixedCurrencyDisplay => $"{ApplicationSettings.FixedCurrencyCode} — Sri Lankan Rupee (Fixed)";

    public string FixedLanguageDisplay => $"{ApplicationSettings.FixedApplicationLanguage} (Workstation Default)";

    public string SelectedDateFormat
    {
        get => _selectedDateFormat;
        set
        {
            if (SetProperty(ref _selectedDateFormat, value))
            {
                OnSettingEdited();
            }
        }
    }

    public string DefaultExportDirectory
    {
        get => _defaultExportDirectory;
        set
        {
            if (SetProperty(ref _defaultExportDirectory, value))
            {
                OnSettingEdited();
            }
        }
    }

    public bool ShowDashboardOperationalTips
    {
        get => _showDashboardOperationalTips;
        set
        {
            if (SetProperty(ref _showDashboardOperationalTips, value))
            {
                OnSettingEdited();
            }
        }
    }

    // Pharmacy Information (Workstation-local)
    public string PharmacyName
    {
        get => _pharmacyName;
        set
        {
            if (SetProperty(ref _pharmacyName, value))
            {
                OnSettingEdited();
            }
        }
    }

    public string PharmacyAddress
    {
        get => _pharmacyAddress;
        set
        {
            if (SetProperty(ref _pharmacyAddress, value))
            {
                OnSettingEdited();
            }
        }
    }

    public string PharmacyPhone
    {
        get => _pharmacyPhone;
        set
        {
            if (SetProperty(ref _pharmacyPhone, value))
            {
                OnSettingEdited();
            }
        }
    }

    public string PharmacyEmail
    {
        get => _pharmacyEmail;
        set
        {
            if (SetProperty(ref _pharmacyEmail, value))
            {
                OnSettingEdited();
            }
        }
    }

    // Security Settings
    public int InactivityTimeoutMinutes
    {
        get => _inactivityTimeoutMinutes;
        set
        {
            if (SetProperty(ref _inactivityTimeoutMinutes, value))
            {
                OnSettingEdited();
            }
        }
    }

    public string CurrentSessionUserDisplay =>
        _sessionService.HasValidSession()
            ? $"{_sessionService.FullName} (@{_sessionService.Username}) — {_sessionService.RoleName}"
            : "No active session";

    public string CurrentSessionLoginTimeDisplay =>
        _sessionService.AuthenticatedAtUtc.HasValue
            ? _sessionService.AuthenticatedAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
            : "—";

    public string CurrentSessionActivityDisplay =>
        _sessionService.LastActivityAtUtc.HasValue
            ? _sessionService.LastActivityAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
            : "—";

    public string PasswordPolicySummary =>
        $"PBKDF2-SHA256 ({PasswordHasher.DefaultIterations:N0} iterations, random 128-bit salt), minimum {PasswordValidator.MinimumLength} characters.";

    // Database Diagnostics (Non-sensitive metadata only)
    public string DatabaseServerAndPort =>
        $"{_databaseConnection.Configuration.Server}:{_databaseConnection.Configuration.Port}";

    public string DatabaseName => _databaseConnection.Configuration.Database;

    public string DatabasePasswordSourceSummary =>
        _databaseConnection.IsPasswordConfigured()
            ? $"Configured via environment variable '{_databaseConnection.Configuration.PasswordEnvironmentVariable}'"
            : $"Not configured (set '{_databaseConnection.Configuration.PasswordEnvironmentVariable}')";

    public string DatabaseStatusLabel
    {
        get => _databaseStatusLabel;
        private set => SetProperty(ref _databaseStatusLabel, value);
    }

    public string DatabaseStatusBadge
    {
        get => _databaseStatusBadge;
        private set => SetProperty(ref _databaseStatusBadge, value);
    }

    public string DatabaseStatusSummary
    {
        get => _databaseStatusSummary;
        private set => SetProperty(ref _databaseStatusSummary, value);
    }

    // About Application (Assembly metadata)
    public string ApplicationName => "MediCarePharmacy Management System";

    public string ApplicationVersion
    {
        get
        {
            Version? version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    public string TechnologyStackSummary =>
        $".NET {Environment.Version.Major} WPF Desktop · C# · MySqlConnector 3.0.0 · MySQL Server 8.0+";

    // Validation & Feedback
    public string DateFormatError
    {
        get => _dateFormatError;
        private set => SetProperty(ref _dateFormatError, value);
    }

    public string ExportDirectoryError
    {
        get => _exportDirectoryError;
        private set => SetProperty(ref _exportDirectoryError, value);
    }

    public string PharmacyNameError
    {
        get => _pharmacyNameError;
        private set => SetProperty(ref _pharmacyNameError, value);
    }

    public string PharmacyAddressError
    {
        get => _pharmacyAddressError;
        private set => SetProperty(ref _pharmacyAddressError, value);
    }

    public string PharmacyPhoneError
    {
        get => _pharmacyPhoneError;
        private set => SetProperty(ref _pharmacyPhoneError, value);
    }

    public string PharmacyEmailError
    {
        get => _pharmacyEmailError;
        private set => SetProperty(ref _pharmacyEmailError, value);
    }

    public string InactivityTimeoutError
    {
        get => _inactivityTimeoutError;
        private set => SetProperty(ref _inactivityTimeoutError, value);
    }

    public string BannerMessage
    {
        get => _bannerMessage;
        private set => SetProperty(ref _bannerMessage, value);
    }

    public bool IsErrorBanner
    {
        get => _isErrorBanner;
        private set => SetProperty(ref _isErrorBanner, value);
    }

    public bool IsSuccessBanner
    {
        get => _isSuccessBanner;
        private set => SetProperty(ref _isSuccessBanner, value);
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set => SetProperty(ref _hasUnsavedChanges, value);
    }

    public string? UnsavedChangesDescription => "Application Settings";

    public ICommand SaveSettingsCommand => _saveSettingsCommand;

    public ICommand ResetDefaultsCommand => _resetDefaultsCommand;

    public ICommand BrowseExportFolderCommand => _browseExportFolderCommand;

    public ICommand ChangePasswordCommand => _changePasswordCommand;

    public ICommand OpenDatabaseDiagnosticsCommand => _openDatabaseDiagnosticsCommand;

    public ICommand CheckDatabaseStatusCommand => _checkDatabaseStatusCommand;

    public void DiscardUnsavedChanges()
    {
        ApplySettingsToFields(_baselineSettings);
        HasUnsavedChanges = false;
    }

    public async Task InitializeAsync()
    {
        if (!CanManageSettings)
        {
            SetErrorBanner(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        SettingsLoadResult loadResult = await _settingsService.LoadAsync();
        ApplySettingsToFields(loadResult.Settings);

        if (loadResult.RecoveredFromCorruption)
        {
            SetErrorBanner(loadResult.StatusMessage);
        }

        OnPropertyChanged(nameof(CurrentSessionUserDisplay));
        OnPropertyChanged(nameof(CurrentSessionLoginTimeDisplay));
        OnPropertyChanged(nameof(CurrentSessionActivityDisplay));

        await CheckDatabaseStatusAsync();
    }

    private async Task SaveSettingsAsync()
    {
        if (!CanManageSettings)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        _hasSubmittedOnce = true;
        ClearBanner();

        ApplicationSettings candidate = BuildSettingsModel();
        IReadOnlyDictionary<string, string> errors = _settingsService.ValidateSettings(candidate);
        ApplyFieldErrors(errors);

        if (errors.Count > 0)
        {
            SetErrorBanner("Please correct the highlighted settings fields before saving.");
            return;
        }

        IsBusy = true;
        RaiseCommandStates();

        try
        {
            SettingsSaveResult result = await _settingsService.SaveSettingsAsync(candidate);
            if (result.IsSuccess && result.SavedSettings is not null)
            {
                ApplySettingsToFields(result.SavedSettings);
                ApplyFieldErrors(new Dictionary<string, string>());
                SetSuccessBanner(result.Message);
                return;
            }

            if (result.FieldErrors.Count > 0)
            {
                ApplyFieldErrors(result.FieldErrors);
            }

            SetErrorBanner(result.Message);
        }
        catch (Exception)
        {
            SetErrorBanner("Unable to save settings due to an unexpected error.");
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private async Task ResetToDefaultsAsync()
    {
        if (!CanManageSettings)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        bool confirmed = _dialogService.Confirm(
            title: "Reset Workstation Settings",
            message: "Reset all General Preferences, Pharmacy Information, and Inactivity Timeout settings on this workstation back to defaults?",
            confirmText: "Reset Defaults",
            cancelText: "Cancel",
            isDestructive: true);

        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        RaiseCommandStates();

        try
        {
            SettingsSaveResult result = await _settingsService.ResetToDefaultsAsync();
            if (result.IsSuccess && result.SavedSettings is not null)
            {
                ApplySettingsToFields(result.SavedSettings);
                ApplyFieldErrors(new Dictionary<string, string>());
                SetSuccessBanner(result.Message);
            }
            else
            {
                SetErrorBanner(result.Message);
            }
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private void BrowseExportFolder()
    {
        OpenFolderDialog dialog = new()
        {
            Title = "Select Default Report Export Folder",
            InitialDirectory = System.IO.Directory.Exists(DefaultExportDirectory)
                ? DefaultExportDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            DefaultExportDirectory = dialog.FolderName;
        }
    }

    private void OpenChangePassword()
    {
        if (!_authorizationService.HasPermission(Permission.ManageOwnProfile))
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        _userDialogService.ShowChangePasswordDialog();
    }

    private async Task CheckDatabaseStatusAsync()
    {
        if (!CanManageSettings)
        {
            return;
        }

        DatabaseStatusLabel = "Checking...";
        DatabaseStatusBadge = "Neutral";
        DatabaseStatusSummary = $"Verifying connection to '{DatabaseName}' on {DatabaseServerAndPort}...";

        DatabaseConnectionTestResult result = await _databaseConnection.TestConnectionAsync();
        if (result.IsSuccess)
        {
            DatabaseStatusLabel = "Connected";
            DatabaseStatusBadge = "Success";
            DatabaseStatusSummary = result.Message;
        }
        else
        {
            DatabaseStatusLabel = "Unavailable";
            DatabaseStatusBadge = "Error";
            DatabaseStatusSummary = result.Message;
        }
    }

    private async Task OpenDatabaseDiagnosticsAsync()
    {
        DatabaseConnectionTestWindow diagnosticWindow = new();

        Window? owner = Application.Current?.MainWindow;
        if (owner is not null && owner != diagnosticWindow)
        {
            diagnosticWindow.Owner = owner;
        }

        diagnosticWindow.ShowDialog();
        await CheckDatabaseStatusAsync();
    }

    private void OnSettingEdited()
    {
        UpdateDirtyState();
        if (_hasSubmittedOnce)
        {
            ApplyFieldErrors(_settingsService.ValidateSettings(BuildSettingsModel()));
        }
    }

    private void UpdateDirtyState()
    {
        ApplicationSettings current = BuildSettingsModel();
        HasUnsavedChanges = !string.Equals(current.DateFormat, _baselineSettings.DateFormat, StringComparison.Ordinal)
            || !string.Equals(current.DefaultExportDirectory, _baselineSettings.DefaultExportDirectory, StringComparison.OrdinalIgnoreCase)
            || current.ShowDashboardOperationalTips != _baselineSettings.ShowDashboardOperationalTips
            || !string.Equals(current.PharmacyName, _baselineSettings.PharmacyName, StringComparison.Ordinal)
            || !string.Equals(current.PharmacyAddress, _baselineSettings.PharmacyAddress, StringComparison.Ordinal)
            || !string.Equals(current.PharmacyPhone, _baselineSettings.PharmacyPhone, StringComparison.Ordinal)
            || !string.Equals(current.PharmacyEmail, _baselineSettings.PharmacyEmail, StringComparison.Ordinal)
            || current.InactivityTimeoutMinutes != _baselineSettings.InactivityTimeoutMinutes;
    }

    private ApplicationSettings BuildSettingsModel() => new()
    {
        DateFormat = SelectedDateFormat,
        DefaultExportDirectory = DefaultExportDirectory,
        ShowDashboardOperationalTips = ShowDashboardOperationalTips,
        PharmacyName = PharmacyName,
        PharmacyAddress = PharmacyAddress,
        PharmacyPhone = PharmacyPhone,
        PharmacyEmail = PharmacyEmail,
        InactivityTimeoutMinutes = InactivityTimeoutMinutes
    };

    private void ApplySettingsToFields(ApplicationSettings settings)
    {
        _baselineSettings = settings;
        _selectedDateFormat = settings.DateFormat;
        _defaultExportDirectory = settings.DefaultExportDirectory;
        _showDashboardOperationalTips = settings.ShowDashboardOperationalTips;
        _pharmacyName = settings.PharmacyName;
        _pharmacyAddress = settings.PharmacyAddress;
        _pharmacyPhone = settings.PharmacyPhone;
        _pharmacyEmail = settings.PharmacyEmail;
        _inactivityTimeoutMinutes = settings.InactivityTimeoutMinutes;
        _hasUnsavedChanges = false;

        OnPropertyChanged(nameof(SelectedDateFormat));
        OnPropertyChanged(nameof(DefaultExportDirectory));
        OnPropertyChanged(nameof(ShowDashboardOperationalTips));
        OnPropertyChanged(nameof(PharmacyName));
        OnPropertyChanged(nameof(PharmacyAddress));
        OnPropertyChanged(nameof(PharmacyPhone));
        OnPropertyChanged(nameof(PharmacyEmail));
        OnPropertyChanged(nameof(InactivityTimeoutMinutes));
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> errors)
    {
        DateFormatError = errors.GetValueOrDefault(nameof(ApplicationSettings.DateFormat), string.Empty);
        ExportDirectoryError = errors.GetValueOrDefault(nameof(ApplicationSettings.DefaultExportDirectory), string.Empty);
        PharmacyNameError = errors.GetValueOrDefault(nameof(ApplicationSettings.PharmacyName), string.Empty);
        PharmacyAddressError = errors.GetValueOrDefault(nameof(ApplicationSettings.PharmacyAddress), string.Empty);
        PharmacyPhoneError = errors.GetValueOrDefault(nameof(ApplicationSettings.PharmacyPhone), string.Empty);
        PharmacyEmailError = errors.GetValueOrDefault(nameof(ApplicationSettings.PharmacyEmail), string.Empty);
        InactivityTimeoutError = errors.GetValueOrDefault(nameof(ApplicationSettings.InactivityTimeoutMinutes), string.Empty);
    }

    private void RaiseCommandStates()
    {
        _saveSettingsCommand.RaiseCanExecuteChanged();
        _resetDefaultsCommand.RaiseCanExecuteChanged();
        _browseExportFolderCommand.RaiseCanExecuteChanged();
        _changePasswordCommand.RaiseCanExecuteChanged();
        _openDatabaseDiagnosticsCommand.RaiseCanExecuteChanged();
        _checkDatabaseStatusCommand.RaiseCanExecuteChanged();
    }

    private void ClearBanner()
    {
        BannerMessage = string.Empty;
        IsErrorBanner = false;
        IsSuccessBanner = false;
    }

    private void SetErrorBanner(string message)
    {
        BannerMessage = message;
        IsErrorBanner = true;
        IsSuccessBanner = false;
    }

    private void SetSuccessBanner(string message)
    {
        BannerMessage = message;
        IsErrorBanner = false;
        IsSuccessBanner = true;
    }
}
