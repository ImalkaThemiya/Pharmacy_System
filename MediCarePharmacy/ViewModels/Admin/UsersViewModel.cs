using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// Filter dropdown option for role filtering.
/// </summary>
public sealed record RoleFilterOption(uint? RoleId, string DisplayName);

/// <summary>
/// Filter dropdown option for account status filtering.
/// </summary>
public sealed record StatusFilterOption(bool? IsActive, string DisplayName);

/// <summary>
/// ViewModel for Administrator-only User Management (listing, searching, filtering,
/// summary metrics, viewing details, adding, editing, and activating/deactivating accounts).
/// </summary>
public sealed class UsersViewModel : BaseViewModel
{
    private readonly IUserManagementService _userManagementService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IDialogService _dialogService;
    private readonly IUserDialogService _userDialogService;

    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _addUserCommand;
    private readonly RelayCommand _viewUserCommand;
    private readonly AsyncRelayCommand _editUserCommand;
    private readonly RelayCommand _resetPasswordCommand;
    private readonly AsyncRelayCommand _activateUserCommand;
    private readonly AsyncRelayCommand _deactivateUserCommand;
    private readonly RelayCommand _clearFiltersCommand;

    private string _searchText = string.Empty;
    private RoleFilterOption? _selectedRoleFilter;
    private StatusFilterOption? _selectedStatusFilter;
    private User? _selectedUser;

    private int _totalUsersCount;
    private int _activeUsersCount;
    private int _inactiveUsersCount;
    private int _administratorCount;

    private string _statusMessage = string.Empty;
    private bool _isErrorMessage;
    private bool _isSuccessMessage;
    private bool _isInitialized;

    public UsersViewModel()
        : this(
            new UserManagementService(),
            AuthorizationService.Shared,
            new DialogService(),
            new UserDialogService())
    {
    }

    public UsersViewModel(
        IUserManagementService userManagementService,
        IAuthorizationService authorizationService,
        IDialogService dialogService,
        IUserDialogService userDialogService)
    {
        _userManagementService = userManagementService ?? throw new ArgumentNullException(nameof(userManagementService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _userDialogService = userDialogService ?? throw new ArgumentNullException(nameof(userDialogService));

        PageTitle = "User Management";
        PageSubtitle = "Manage staff accounts, role assignments (Administrator, Pharmacist, Cashier, Inventory Manager), and access status";

        Users = new ObservableCollection<User>();
        RoleFilters = new ObservableCollection<RoleFilterOption>
        {
            new(null, "All Roles")
        };
        StatusFilters = new ObservableCollection<StatusFilterOption>
        {
            new(null, "All Statuses"),
            new(true, "Active Only"),
            new(false, "Inactive Only")
        };

        _selectedRoleFilter = RoleFilters[0];
        _selectedStatusFilter = StatusFilters[0];

        _refreshCommand = new AsyncRelayCommand(() => RefreshAsync(), () => CanManageUsers && !IsBusy);
        _addUserCommand = new AsyncRelayCommand(param => OpenAddUserAsync(param), _ => CanManageUsers && !IsBusy);
        _viewUserCommand = new RelayCommand(ExecuteViewUser, CanViewUser);
        _editUserCommand = new AsyncRelayCommand(OpenEditUserAsync, CanEditUser);
        _resetPasswordCommand = new RelayCommand(ExecuteResetPassword, CanResetPassword);
        _activateUserCommand = new AsyncRelayCommand(ActivateUserAsync, CanActivateUser);
        _deactivateUserCommand = new AsyncRelayCommand(DeactivateUserAsync, CanDeactivateUser);
        _clearFiltersCommand = new RelayCommand(ExecuteClearFilters, () => !IsBusy);

        _isInitialized = true;
    }

    public ObservableCollection<User> Users { get; }

    public ObservableCollection<RoleFilterOption> RoleFilters { get; }

    public ObservableCollection<StatusFilterOption> StatusFilters { get; }

    public bool CanManageUsers => _authorizationService.HasPermission(Permission.ManageUsers);

    public bool HasNoUsers => Users.Count == 0;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value) && _isInitialized && CanManageUsers)
            {
                _ = LoadUsersAsync();
            }
        }
    }

    public RoleFilterOption? SelectedRoleFilter
    {
        get => _selectedRoleFilter;
        set
        {
            if (SetProperty(ref _selectedRoleFilter, value) && _isInitialized && CanManageUsers)
            {
                _ = LoadUsersAsync();
            }
        }
    }

    public StatusFilterOption? SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (SetProperty(ref _selectedStatusFilter, value) && _isInitialized && CanManageUsers)
            {
                _ = LoadUsersAsync();
            }
        }
    }

    public User? SelectedUser
    {
        get => _selectedUser;
        set
        {
            if (SetProperty(ref _selectedUser, value))
            {
                RaiseRowCommandStates();
            }
        }
    }

    public int TotalUsersCount
    {
        get => _totalUsersCount;
        private set => SetProperty(ref _totalUsersCount, value);
    }

    public int ActiveUsersCount
    {
        get => _activeUsersCount;
        private set => SetProperty(ref _activeUsersCount, value);
    }

    public int InactiveUsersCount
    {
        get => _inactiveUsersCount;
        private set => SetProperty(ref _inactiveUsersCount, value);
    }

    public int AdministratorCount
    {
        get => _administratorCount;
        private set => SetProperty(ref _administratorCount, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsErrorMessage
    {
        get => _isErrorMessage;
        private set => SetProperty(ref _isErrorMessage, value);
    }

    public bool IsSuccessMessage
    {
        get => _isSuccessMessage;
        private set => SetProperty(ref _isSuccessMessage, value);
    }

    public ICommand RefreshCommand => _refreshCommand;

    public ICommand AddUserCommand => _addUserCommand;

    public ICommand ViewUserCommand => _viewUserCommand;

    public ICommand EditUserCommand => _editUserCommand;

    public ICommand ResetPasswordCommand => _resetPasswordCommand;

    public ICommand ActivateUserCommand => _activateUserCommand;

    public ICommand DeactivateUserCommand => _deactivateUserCommand;

    public ICommand ClearFiltersCommand => _clearFiltersCommand;

    public async Task InitializeAsync()
    {
        if (!CanManageUsers)
        {
            SetErrorStatus(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        await LoadRoleFiltersAsync();
        await LoadUsersAsync();
    }

    public async Task RefreshAsync()
    {
        if (!EnsureAuthorized())
        {
            return;
        }

        await LoadRoleFiltersAsync();
        await LoadUsersAsync();
    }

    public async Task LoadUsersAsync()
    {
        if (!EnsureAuthorized())
        {
            return;
        }

        IsBusy = true;
        RaiseAllCommandStates();

        try
        {
            UserSearchFilter filter = new()
            {
                SearchText = SearchText,
                RoleId = SelectedRoleFilter?.RoleId,
                IsActive = SelectedStatusFilter?.IsActive
            };

            UserListResult result = await _userManagementService.LoadUsersAsync(filter);
            if (!result.IsSuccess)
            {
                Users.Clear();
                OnPropertyChanged(nameof(HasNoUsers));
                SetErrorStatus(result.Message);
                return;
            }

            Users.Clear();
            foreach (User user in result.Users)
            {
                Users.Add(user);
            }

            OnPropertyChanged(nameof(HasNoUsers));
            TotalUsersCount = result.Summary.TotalUsers;
            ActiveUsersCount = result.Summary.ActiveUsers;
            InactiveUsersCount = result.Summary.InactiveUsers;
            AdministratorCount = result.Summary.AdministratorCount;

            if (IsErrorMessage)
            {
                ClearStatus();
            }
        }
        catch (Exception)
        {
            SetErrorStatus("Unable to load user accounts. Please verify database connectivity and try again.");
        }
        finally
        {
            IsBusy = false;
            RaiseAllCommandStates();
        }
    }

    private async Task LoadRoleFiltersAsync()
    {
        try
        {
            IReadOnlyList<Role> roles = await _userManagementService.GetActiveRolesAsync();
            uint? previousRoleId = SelectedRoleFilter?.RoleId;

            _isInitialized = false;
            try
            {
                RoleFilters.Clear();
                RoleFilters.Add(new RoleFilterOption(null, "All Roles"));
                foreach (Role role in roles)
                {
                    RoleFilters.Add(new RoleFilterOption(role.RoleId, role.RoleName));
                }

                SelectedRoleFilter = RoleFilters.FirstOrDefault(r => r.RoleId == previousRoleId) ?? RoleFilters[0];
            }
            finally
            {
                _isInitialized = true;
            }
        }
        catch (AuthorizationDeniedException ex)
        {
            SetErrorStatus(ex.Message);
        }
        catch (Exception)
        {
            // Role dropdown retains 'All Roles' if roles lookup fails; LoadUsersAsync reports connectivity error.
        }
    }

    private async Task OpenAddUserAsync(object? _)
    {
        if (!EnsureAuthorized())
        {
            return;
        }

        IReadOnlyList<Role> activeRoles;
        try
        {
            activeRoles = await _userManagementService.GetActiveRolesAsync();
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
            SetErrorStatus(ex.Message);
            return;
        }
        catch (Exception)
        {
            SetErrorStatus("Unable to load active roles from the database.");
            return;
        }

        if (activeRoles.Count == 0)
        {
            SetErrorStatus("No active system roles were found. Seed roles before creating users.");
            return;
        }

        User? created = _userDialogService.ShowAddUserDialog(activeRoles);
        if (created is not null)
        {
            await LoadUsersAsync();
            SetSuccessStatus($"User '{created.Username}' ({created.RoleName}) created successfully.");
        }
    }

    private void ExecuteViewUser(object? parameter)
    {
        if (!EnsureAuthorized())
        {
            return;
        }

        User? target = ResolveTargetUser(parameter);
        if (target is null)
        {
            return;
        }

        _userDialogService.ShowUserDetailsDialog(target);
    }

    private async Task OpenEditUserAsync(object? parameter)
    {
        if (!EnsureAuthorized())
        {
            return;
        }

        User? target = ResolveTargetUser(parameter);
        if (target is null)
        {
            return;
        }

        IReadOnlyList<Role> activeRoles;
        User? latestUser;
        try
        {
            activeRoles = await _userManagementService.GetActiveRolesAsync();
            latestUser = await _userManagementService.GetUserDetailsAsync(target.UserId) ?? target;
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
            SetErrorStatus(ex.Message);
            return;
        }
        catch (Exception)
        {
            SetErrorStatus("Unable to retrieve latest user details from the database.");
            return;
        }

        User? updated = _userDialogService.ShowEditUserDialog(latestUser, activeRoles);
        if (updated is not null)
        {
            await LoadUsersAsync();
            SetSuccessStatus($"User '{updated.Username}' updated successfully.");
        }
    }

    private void ExecuteResetPassword(object? parameter)
    {
        if (!EnsureAuthorized())
        {
            return;
        }

        User? target = ResolveTargetUser(parameter);
        if (target is null)
        {
            return;
        }

        uint? currentUserId = _authorizationService.GetCurrentUserId();
        if (currentUserId.HasValue && target.UserId == currentUserId.Value)
        {
            SetErrorStatus("Use My Profile -> Change Password to update your own Administrator password.");
            return;
        }

        if (!target.IsActive)
        {
            SetErrorStatus($"User '{target.Username}' is inactive. Activate the account before resetting its password.");
            return;
        }

        bool confirmed = _dialogService.Confirm(
            title: "Reset User Password",
            message: $"Proceed to reset the password for '{target.FullName}' (@{target.Username})? You will be asked to confirm your Administrator password and enter a new password for this user.",
            confirmText: "Continue",
            cancelText: "Cancel",
            isDestructive: true);

        if (!confirmed)
        {
            return;
        }

        if (_userDialogService.ShowResetPasswordDialog(target))
        {
            SetSuccessStatus($"Password for '{target.Username}' ({target.RoleName}) has been reset.");
        }
    }

    private async Task ActivateUserAsync(object? parameter)
    {
        await ChangeActiveStatusAsync(parameter, activate: true);
    }

    private async Task DeactivateUserAsync(object? parameter)
    {
        await ChangeActiveStatusAsync(parameter, activate: false);
    }

    private async Task ChangeActiveStatusAsync(object? parameter, bool activate)
    {
        if (!EnsureAuthorized())
        {
            return;
        }

        User? target = ResolveTargetUser(parameter);
        if (target is null)
        {
            return;
        }

        bool confirmed = _dialogService.Confirm(
            title: activate ? "Activate User Account" : "Deactivate User Account",
            message: activate
                ? $"Activate '{target.FullName}' (@{target.Username})? They will be permitted to sign in according to their assigned '{target.RoleName}' role."
                : $"Deactivate '{target.FullName}' (@{target.Username})? Their historical sales, purchases, and audit records will remain intact, but they will no longer be able to sign in.",
            confirmText: activate ? "Activate" : "Deactivate",
            cancelText: "Cancel",
            isDestructive: !activate);

        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        RaiseAllCommandStates();

        try
        {
            UserOperationResult result = await _userManagementService
                .SetUserActiveStatusAsync(target.UserId, activate);

            if (!result.IsSuccess)
            {
                if (result.FailureReason == UserOperationFailureReason.Unauthorized)
                {
                    _dialogService.ShowAccessDenied(result.Message);
                }

                SetErrorStatus(result.Message);
                return;
            }

            await LoadUsersAsync();
            SetSuccessStatus(result.Message);
        }
        catch (Exception)
        {
            SetErrorStatus("Unable to update user status due to a system or connectivity error.");
        }
        finally
        {
            IsBusy = false;
            RaiseAllCommandStates();
        }
    }

    private void ExecuteClearFilters()
    {
        _isInitialized = false;
        try
        {
            SearchText = string.Empty;
            SelectedRoleFilter = RoleFilters.FirstOrDefault();
            SelectedStatusFilter = StatusFilters.FirstOrDefault();
        }
        finally
        {
            _isInitialized = true;
        }

        if (CanManageUsers)
        {
            _ = LoadUsersAsync();
        }
    }

    private bool EnsureAuthorized()
    {
        if (CanManageUsers)
        {
            return true;
        }

        _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
        SetErrorStatus(AuthorizationDeniedException.DefaultMessage);
        return false;
    }

    private bool CanViewUser(object? parameter) =>
        CanManageUsers && !IsBusy && ResolveTargetUser(parameter) is not null;

    private bool CanEditUser(object? parameter) =>
        CanManageUsers && !IsBusy && ResolveTargetUser(parameter) is not null;

    private bool CanResetPassword(object? parameter)
    {
        User? target = ResolveTargetUser(parameter);
        if (!CanManageUsers || IsBusy || target is null || !target.IsActive)
        {
            return false;
        }

        uint? currentUserId = _authorizationService.GetCurrentUserId();
        return !currentUserId.HasValue || target.UserId != currentUserId.Value;
    }

    private bool CanActivateUser(object? parameter)
    {
        User? target = ResolveTargetUser(parameter);
        return CanManageUsers && !IsBusy && target is not null && !target.IsActive;
    }

    private bool CanDeactivateUser(object? parameter)
    {
        User? target = ResolveTargetUser(parameter);
        if (!CanManageUsers || IsBusy || target is null || !target.IsActive)
        {
            return false;
        }

        uint? currentUserId = _authorizationService.GetCurrentUserId();
        return !currentUserId.HasValue || target.UserId != currentUserId.Value;
    }

    private User? ResolveTargetUser(object? parameter) =>
        parameter as User ?? SelectedUser;

    private void RaiseAllCommandStates()
    {
        _refreshCommand.RaiseCanExecuteChanged();
        _addUserCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        RaiseRowCommandStates();
    }

    private void RaiseRowCommandStates()
    {
        _viewUserCommand.RaiseCanExecuteChanged();
        _editUserCommand.RaiseCanExecuteChanged();
        _resetPasswordCommand.RaiseCanExecuteChanged();
        _activateUserCommand.RaiseCanExecuteChanged();
        _deactivateUserCommand.RaiseCanExecuteChanged();
    }

    private void ClearStatus()
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;
        IsSuccessMessage = false;
    }

    private void SetErrorStatus(string message)
    {
        StatusMessage = message;
        IsErrorMessage = true;
        IsSuccessMessage = false;
    }

    private void SetSuccessStatus(string message)
    {
        StatusMessage = message;
        IsErrorMessage = false;
        IsSuccessMessage = true;
    }
}
