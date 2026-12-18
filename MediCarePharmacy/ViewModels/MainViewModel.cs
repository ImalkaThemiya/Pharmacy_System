using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Navigation;

namespace MediCarePharmacy.ViewModels;

/// <summary>
/// Shell ViewModel coordinating left-sidebar navigation, RBAC-filtered destinations,
/// active page header metadata, authenticated session display, and the main content region.
/// </summary>
public sealed class MainViewModel : BaseViewModel
{
    private readonly INavigationService _navigationService;
    private readonly ISessionService _sessionService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IDialogService? _dialogService;
    private readonly ILogoutService _logoutService;
    private readonly ISettingsService _settingsService;
    private readonly IUserDialogService _userDialogService;
    private readonly IReadOnlyList<NavigationItem> _allNavigationItems;
    private readonly RelayCommand _navigateCommand;
    private readonly RelayCommand _openProfileCommand;
    private readonly RelayCommand _changePasswordCommand;
    private readonly AsyncRelayCommand _logoutCommand;

    private BaseViewModel? _currentViewModel;
    private string _currentPageTitle = "Dashboard";
    private string _currentPageSubtitle = string.Empty;
    private string _accessDeniedFeedback = string.Empty;
    private uint? _lastAuthenticatedUserId;
    private string? _lastAuthenticatedRoleName;

    public MainViewModel()
        : this(
            NavigationBootstrapper.CreateConfiguredNavigationService(AuthorizationService.Shared),
            SessionService.Shared,
            AuthorizationService.Shared,
            new DialogService(),
            new LogoutService(),
            SettingsService.Shared)
    {
    }

    public MainViewModel(INavigationService navigationService)
        : this(
            navigationService,
            SessionService.Shared,
            AuthorizationService.Shared,
            new DialogService(),
            new LogoutService(),
            SettingsService.Shared)
    {
    }

    public MainViewModel(INavigationService navigationService, ISessionService sessionService)
        : this(
            navigationService,
            sessionService,
            AuthorizationService.Shared,
            null,
            null,
            SettingsService.Shared)
    {
    }

    public MainViewModel(
        INavigationService navigationService,
        ISessionService sessionService,
        IAuthorizationService authorizationService,
        IDialogService? dialogService = null,
        ILogoutService? logoutService = null,
        ISettingsService? settingsService = null,
        IUserDialogService? userDialogService = null)
    {
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _dialogService = dialogService;
        _logoutService = logoutService ?? new LogoutService(
            _sessionService,
            _dialogService ?? new DialogService(),
            PendingOperationTracker.Shared);
        _settingsService = settingsService ?? SettingsService.Shared;
        _userDialogService = userDialogService ?? new UserDialogService();

        _navigationService.CurrentViewModelChanged += OnCurrentViewModelChanged;
        _sessionService.SessionChanged += OnSessionChanged;
        _authorizationService.AuthorizationChanged += OnAuthorizationChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;

        _allNavigationItems = BuildAllNavigationItems();
        NavigationItems = new ObservableCollection<NavigationItem>();
        _navigateCommand = new RelayCommand(ExecuteNavigate, CanExecuteNavigate);
        _openProfileCommand = new RelayCommand(
            _ => ExecuteNavigate(NavigationKey.Profile),
            _ => CanExecuteNavigate(NavigationKey.Profile));
        _changePasswordCommand = new RelayCommand(
            _ => ExecuteChangePassword(),
            _ => CanAccessAccountActions && !IsBusy);
        _logoutCommand = new AsyncRelayCommand(ExecuteLogoutAsync, () => _authorizationService.IsAuthenticated() && !IsBusy);

        _lastAuthenticatedUserId = _authorizationService.IsAuthenticated() ? _sessionService.UserId : null;
        _lastAuthenticatedRoleName = _authorizationService.IsAuthenticated() ? _sessionService.RoleName : null;

        RefreshAuthorizedNavigationItems();

        if (_navigationService.CanNavigateTo(NavigationKey.Dashboard))
        {
            _navigationService.NavigateTo(NavigationKey.Dashboard);
        }
    }

    public ObservableCollection<NavigationItem> NavigationItems { get; }

    public ICommand NavigateCommand => _navigateCommand;

    public ICommand OpenProfileCommand => _openProfileCommand;

    public ICommand ChangePasswordCommand => _changePasswordCommand;

    public ICommand LogoutCommand => _logoutCommand;

    public bool CanAccessAccountActions =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManageOwnProfile);

    public bool IsProfileSelected => _navigationService.CurrentKey == NavigationKey.Profile;

    public string PharmacyDisplayName =>
        string.IsNullOrWhiteSpace(_settingsService.CurrentSettings.PharmacyName)
            ? "MediCarePharmacy"
            : _settingsService.CurrentSettings.PharmacyName;

    public string SessionTimeoutNotice =>
        $"Auto-lock: {_settingsService.CurrentSettings.InactivityTimeoutMinutes} min inactivity";

    public BaseViewModel? CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public string CurrentPageTitle
    {
        get => _currentPageTitle;
        private set => SetProperty(ref _currentPageTitle, value);
    }

    public string CurrentPageSubtitle
    {
        get => _currentPageSubtitle;
        private set => SetProperty(ref _currentPageSubtitle, value);
    }

    public string AccessDeniedFeedback
    {
        get => _accessDeniedFeedback;
        private set => SetProperty(ref _accessDeniedFeedback, value);
    }

    public string CurrentUserInitials =>
        _authorizationService.IsAuthenticated()
            ? UserInputValidator.ComputeInitials(_sessionService.FullName, _sessionService.Username)
            : "--";

    public string CurrentUserDisplayName =>
        _authorizationService.IsAuthenticated() && !string.IsNullOrWhiteSpace(_sessionService.FullName)
            ? _sessionService.FullName!
            : "Not Signed In";

    public string CurrentUserRole =>
        _authorizationService.IsAuthenticated() && !string.IsNullOrWhiteSpace(_sessionService.RoleName)
            ? (!string.IsNullOrWhiteSpace(_sessionService.Username)
                ? $"{_sessionService.RoleName} (@{_sessionService.Username})"
                : _sessionService.RoleName!)
            : "No Active Session";

    public void Detach()
    {
        _navigationService.CurrentViewModelChanged -= OnCurrentViewModelChanged;
        _sessionService.SessionChanged -= OnSessionChanged;
        _authorizationService.AuthorizationChanged -= OnAuthorizationChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _navigationService.ClearCurrentView();
        CurrentViewModel = null;
    }

    private async Task ExecuteLogoutAsync()
    {
        IsBusy = true;
        _changePasswordCommand.RaiseCanExecuteChanged();
        _logoutCommand.RaiseCanExecuteChanged();

        try
        {
            await _logoutService.LogoutAsync(_navigationService);
        }
        finally
        {
            IsBusy = false;
            _changePasswordCommand.RaiseCanExecuteChanged();
            _logoutCommand.RaiseCanExecuteChanged();
        }
    }

    private void ExecuteChangePassword()
    {
        AccessDeniedFeedback = string.Empty;

        if (!CanAccessAccountActions)
        {
            AccessDeniedFeedback = AuthorizationDeniedException.DefaultMessage;
            _dialogService?.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        if (PendingOperationTracker.Shared.HasActiveOperations)
        {
            AccessDeniedFeedback = "A database transaction is currently in progress. Please wait for it to finish before changing your password.";
            return;
        }

        _userDialogService.ShowChangePasswordDialog();
    }

    private bool CanExecuteNavigate(object? parameter)
    {
        if (!TryExtractNavigationKey(parameter, out NavigationKey key))
        {
            return false;
        }

        return _authorizationService.CanAccessNavigation(key)
            && _navigationService.CanNavigateTo(key);
    }

    private void ExecuteNavigate(object? parameter)
    {
        AccessDeniedFeedback = string.Empty;

        if (!TryExtractNavigationKey(parameter, out NavigationKey key))
        {
            return;
        }

        if (!_authorizationService.CanAccessNavigation(key) || !_navigationService.CanNavigateTo(key))
        {
            AccessDeniedFeedback = AuthorizationDeniedException.DefaultMessage;
            _dialogService?.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        if (_navigationService.CurrentKey != key && PendingOperationTracker.Shared.HasActiveOperations)
        {
            AccessDeniedFeedback = "A database transaction is currently in progress. Please wait for it to finish before navigating away.";
            return;
        }

        if (_navigationService.CurrentKey != key
            && CurrentViewModel is IUnsavedChangesAware { HasUnsavedChanges: true } unsaved
            && _dialogService is not null)
        {
            string message = string.IsNullOrWhiteSpace(unsaved.UnsavedChangesDescription)
                ? "Your changes have not been saved. Leaving this page will discard your changes."
                : $"You have {unsaved.UnsavedChangesDescription} that has not been saved. Leaving this page will discard your changes.";

            bool discard = _dialogService.Confirm(
                title: "Discard Unsaved Changes?",
                message: message,
                confirmText: "Discard Changes",
                cancelText: "Continue Editing",
                isDestructive: true);

            if (!discard)
            {
                return;
            }

            unsaved.DiscardUnsavedChanges();
        }

        try
        {
            _navigationService.NavigateTo(key);
        }
        catch (AuthorizationDeniedException ex)
        {
            AccessDeniedFeedback = ex.Message;
            _dialogService?.ShowAccessDenied(ex.Message);
        }
    }

    private static bool TryExtractNavigationKey(object? parameter, out NavigationKey key)
    {
        if (parameter is NavigationItem item)
        {
            key = item.Key;
            return true;
        }

        if (parameter is NavigationKey directKey)
        {
            key = directKey;
            return true;
        }

        key = default;
        return false;
    }

    private void OnCurrentViewModelChanged(object? sender, EventArgs e)
    {
        CurrentViewModel = _navigationService.CurrentViewModel;
        CurrentPageTitle = CurrentViewModel?.PageTitle ?? "MediCarePharmacy";
        CurrentPageSubtitle = CurrentViewModel?.PageSubtitle ?? string.Empty;

        OnPropertyChanged(nameof(IsProfileSelected));
        UpdateSelectedNavigationState();
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        DispatchRefreshSessionAndPermissions();
    }

    private void OnAuthorizationChanged(object? sender, EventArgs e)
    {
        DispatchRefreshSessionAndPermissions();
    }

    private void DispatchRefreshSessionAndPermissions()
    {
        System.Windows.Threading.Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(RefreshSessionAndPermissions);
            return;
        }

        RefreshSessionAndPermissions();
    }

    private void OnSettingsChanged(object? sender, Models.ApplicationSettings e)
    {
        OnPropertyChanged(nameof(PharmacyDisplayName));
        OnPropertyChanged(nameof(SessionTimeoutNotice));
    }

    private void RefreshSessionAndPermissions()
    {
        bool isAuthenticated = _authorizationService.IsAuthenticated();
        uint? currentUserId = isAuthenticated ? _sessionService.UserId : null;
        string? currentRoleName = isAuthenticated ? _sessionService.RoleName : null;

        bool identityOrRoleChanged =
            _lastAuthenticatedUserId != currentUserId
            || !string.Equals(_lastAuthenticatedRoleName, currentRoleName, StringComparison.OrdinalIgnoreCase);

        _lastAuthenticatedUserId = currentUserId;
        _lastAuthenticatedRoleName = currentRoleName;

        OnPropertyChanged(nameof(CurrentUserInitials));
        OnPropertyChanged(nameof(CurrentUserDisplayName));
        OnPropertyChanged(nameof(CurrentUserRole));
        OnPropertyChanged(nameof(CanAccessAccountActions));
        OnPropertyChanged(nameof(IsProfileSelected));

        RefreshAuthorizedNavigationItems();
        _navigateCommand.RaiseCanExecuteChanged();
        _openProfileCommand.RaiseCanExecuteChanged();
        _changePasswordCommand.RaiseCanExecuteChanged();
        _logoutCommand.RaiseCanExecuteChanged();

        if (!isAuthenticated)
        {
            AccessDeniedFeedback = string.Empty;
            _navigationService.ClearCurrentView();
            return;
        }

        if (identityOrRoleChanged)
        {
            // Always clear previous user's view and sensitive cached state on login, user switch, or role change.
            AccessDeniedFeedback = string.Empty;
            _navigationService.ClearCurrentView();

            if (_navigationService.CanNavigateTo(NavigationKey.Dashboard))
            {
                _navigationService.NavigateTo(NavigationKey.Dashboard);
            }

            return;
        }

        NavigationKey? currentKey = _navigationService.CurrentKey;
        if (currentKey.HasValue && !_authorizationService.CanAccessNavigation(currentKey.Value))
        {
            if (_navigationService.CanNavigateTo(NavigationKey.Dashboard))
            {
                _navigationService.NavigateTo(NavigationKey.Dashboard);
            }
            else
            {
                _navigationService.ClearCurrentView();
            }
        }
        else if (!currentKey.HasValue && _navigationService.CanNavigateTo(NavigationKey.Dashboard))
        {
            _navigationService.NavigateTo(NavigationKey.Dashboard);
        }
    }

    private void RefreshAuthorizedNavigationItems()
    {
        NavigationItems.Clear();

        foreach (NavigationItem item in _allNavigationItems)
        {
            if (_authorizationService.CanAccessNavigation(item.Key))
            {
                NavigationItems.Add(item);
            }
            else
            {
                item.IsSelected = false;
            }
        }

        UpdateSelectedNavigationState();
    }

    private void UpdateSelectedNavigationState()
    {
        NavigationKey? activeKey = _navigationService.CurrentKey;
        foreach (NavigationItem item in NavigationItems)
        {
            item.IsSelected = activeKey.HasValue && item.Key == activeKey.Value;
        }
    }

    private static IReadOnlyList<NavigationItem> BuildAllNavigationItems()
    {
        return
        [
            new(NavigationKey.Dashboard, "Dashboard",
                "M3,13H11V3H3M3,21H11V15H3M13,21H21V11H13M13,3V9H21V3"),
            new(NavigationKey.Medicines, "Medicines",
                "M4.22,11.29L11.29,4.22C13.64,1.88 17.43,1.88 19.78,4.22C22.12,6.56 22.12,10.36 19.78,12.71L12.71,19.78C10.36,22.12 6.56,22.12 4.22,19.78C1.88,17.43 1.88,13.64 4.22,11.29M5.64,12.71C4.59,13.75 4.24,15.24 4.6,16.57L10.59,10.59L14.83,14.83L18.36,11.29C19.93,9.73 19.93,7.2 18.36,5.64C16.8,4.07 14.27,4.07 12.71,5.64L5.64,12.71Z"),
            new(NavigationKey.Inventory, "Inventory",
                "M20,2H4C3,2 2,2.9 2,4V7.01C2,7.73 2.43,8.35 3,8.7V20C3,21.1 4.1,22 5,22H19C19.9,22 21,21.1 21,20V8.7C21.57,8.35 22,7.73 22,7.01V4C22,2.9 21,2 20,2M19,20H5V9H19V20M20,7H4V4H20V7M9,12H15V14H9V12Z"),
            new(NavigationKey.Suppliers, "Suppliers",
                "M18,18.5A1.5,1.5 0 0,1 16.5,17A1.5,1.5 0 0,1 18,15.5A1.5,1.5 0 0,1 19.5,17A1.5,1.5 0 0,1 18,18.5M19.5,9.5L21.46,12H17V9.5M6,18.5A1.5,1.5 0 0,1 4.5,17A1.5,1.5 0 0,1 6,15.5A1.5,1.5 0 0,1 7.5,17A1.5,1.5 0 0,1 6,18.5M20,8H17V4H3C1.89,4 1,4.89 1,6V17H3A3,3 0 0,0 6,20A3,3 0 0,0 9,17H15A3,3 0 0,0 18,20A3,3 0 0,0 21,17H23V12L20,8Z"),
            new(NavigationKey.Purchases, "Purchases",
                "M19,3H14.82C14.4,1.84 13.3,1 12,1C10.7,1 9.6,1.84 9.18,3H5A2,2 0 0,0 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19V5A2,2 0 0,0 19,3M12,3A1,1 0 0,1 13,4A1,1 0 0,1 12,5A1,1 0 0,1 11,4A1,1 0 0,1 12,3M7,7H17V9H7V7M7,11H17V13H7V11M7,15H14V17H7V15Z"),
            new(NavigationKey.SalesPos, "Sales / POS",
                "M17,18A2,2 0 0,1 19,20A2,2 0 0,1 17,22C15.89,22 15,21.1 15,20C15,18.89 15.89,18 17,18M1,2H4.27L5.21,4H20A1,1 0 0,1 21,5C21,5.17 20.95,5.34 20.88,5.5L17.3,11.97C16.96,12.58 16.3,13 15.55,13H8.1L7.2,14.63L7.17,14.75A0.25,0.25 0 0,0 7.42,15H19V17H7C5.89,17 5,16.1 5,15C5,14.65 5.09,14.32 5.24,14.04L6.6,11.59L3,4H1V2M7,18A2,2 0 0,1 9,20A2,2 0 0,1 7,22C5.89,22 5,21.1 5,20C5,18.89 5.89,18 7,18Z"),
            new(NavigationKey.Customers, "Customers",
                "M16,13C15.71,13 15.38,13 15.03,13.05C16.19,13.89 17,15 17,16.5V19H23V16.5C23,14.17 18.33,13 16,13M8,13C5.67,13 1,14.17 1,16.5V19H15V16.5C15,14.17 10.33,13 8,13M8,11A3,3 0 0,0 11,8A3,3 0 0,0 8,5A3,3 0 0,0 5,8A3,3 0 0,0 8,11M16,11A3,3 0 0,0 19,8A3,3 0 0,0 16,5A3,3 0 0,0 13,8A3,3 0 0,0 16,11Z"),
            new(NavigationKey.Users, "Users",
                "M12,4A4,4 0 0,1 16,8A4,4 0 0,1 12,12A4,4 0 0,1 8,8A4,4 0 0,1 12,4M12,14C16.42,14 20,15.79 20,18V20H4V18C4,15.79 7.58,14 12,14Z"),
            new(NavigationKey.Reports, "Reports",
                "M22,21H2V3H4V19H6V10H10V19H12V6H16V19H18V14H22V21Z"),
            new(NavigationKey.Settings, "Settings",
                "M12,15.5A3.5,3.5 0 0,1 8.5,12A3.5,3.5 0 0,1 12,8.5A3.5,3.5 0 0,1 15.5,12A3.5,3.5 0 0,1 12,15.5M19.43,12.97C19.47,12.65 19.5,12.33 19.5,12C19.5,11.67 19.47,11.34 19.43,11L21.54,9.37C21.73,9.22 21.78,8.95 21.66,8.73L19.66,5.27C19.54,5.05 19.27,4.96 19.05,5.05L16.56,6.05C16.04,5.66 15.5,5.32 14.87,5.07L14.5,2.42C14.46,2.18 14.25,2 14,2H10C9.75,2 9.54,2.18 9.5,2.42L9.13,5.07C8.5,5.32 7.96,5.66 7.44,6.05L4.95,5.05C4.73,4.96 4.46,5.05 4.34,5.27L2.34,8.73C2.21,8.95 2.27,9.22 2.46,9.37L4.57,11C4.53,11.34 4.5,11.67 4.5,12C4.5,12.33 4.53,12.65 4.57,12.97L2.46,14.63C2.27,14.78 2.21,15.05 2.34,15.27L4.34,18.73C4.46,18.95 4.73,19.03 4.95,18.95L7.44,17.94C7.96,18.34 8.5,18.68 9.13,18.93L9.5,21.58C9.54,21.82 9.75,22 10,22H14C14.25,22 14.46,21.82 14.5,21.58L14.87,18.93C15.5,18.67 16.04,18.34 16.56,17.94L19.05,18.95C19.27,19.03 19.54,18.95 19.66,18.73L21.66,15.27C21.78,15.05 21.73,14.78 21.54,14.63L19.43,12.97Z")
        ];
    }
}
