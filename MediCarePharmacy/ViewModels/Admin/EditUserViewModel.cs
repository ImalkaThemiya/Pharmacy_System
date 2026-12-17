using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// ViewModel for editing permitted user details (excludes passwords and password hashes).
/// </summary>
public sealed class EditUserViewModel : BaseViewModel
{
    private readonly IUserManagementService _userManagementService;
    private readonly uint _userId;
    private readonly AsyncRelayCommand _saveCommand;
    private readonly RelayCommand _cancelCommand;

    private string _fullName;
    private string _username;
    private string _email;
    private string _phone;
    private Role? _selectedRole;
    private bool _isAccountActive;

    private string _fullNameError = string.Empty;
    private string _usernameError = string.Empty;
    private string _emailError = string.Empty;
    private string _phoneError = string.Empty;
    private string _roleError = string.Empty;
    private string _bannerMessage = string.Empty;
    private bool _hasSubmittedOnce;

    public EditUserViewModel(
        IUserManagementService userManagementService,
        User existingUser,
        IReadOnlyList<Role> activeRoles)
    {
        _userManagementService = userManagementService ?? throw new ArgumentNullException(nameof(userManagementService));
        ArgumentNullException.ThrowIfNull(existingUser);
        ArgumentNullException.ThrowIfNull(activeRoles);

        _userId = existingUser.UserId;
        _fullName = existingUser.FullName;
        _username = existingUser.Username;
        _email = existingUser.Email ?? string.Empty;
        _phone = existingUser.Phone ?? string.Empty;
        _isAccountActive = existingUser.IsActive;

        PageTitle = "Edit User";
        PageSubtitle = $"Update profile, role assignment, and status for @{existingUser.Username}";

        ActiveRoles = new ObservableCollection<Role>(activeRoles.Where(r => r.IsActive));
        _selectedRole = ActiveRoles.FirstOrDefault(r => r.RoleId == existingUser.RoleId)
            ?? ActiveRoles.FirstOrDefault(r =>
                string.Equals(r.RoleName, existingUser.RoleName, StringComparison.OrdinalIgnoreCase));

        _saveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
        _cancelCommand = new RelayCommand(() => RequestClose?.Invoke(this, false), () => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public ObservableCollection<Role> ActiveRoles { get; }

    public User? UpdatedUser { get; private set; }

    public uint UserId => _userId;

    public string FullName
    {
        get => _fullName;
        set
        {
            if (SetProperty(ref _fullName, value) && _hasSubmittedOnce)
            {
                RefreshFieldErrors();
            }
        }
    }

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value) && _hasSubmittedOnce)
            {
                RefreshFieldErrors();
            }
        }
    }

    public string Email
    {
        get => _email;
        set
        {
            if (SetProperty(ref _email, value) && _hasSubmittedOnce)
            {
                RefreshFieldErrors();
            }
        }
    }

    public string Phone
    {
        get => _phone;
        set
        {
            if (SetProperty(ref _phone, value) && _hasSubmittedOnce)
            {
                RefreshFieldErrors();
            }
        }
    }

    public Role? SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (SetProperty(ref _selectedRole, value) && _hasSubmittedOnce)
            {
                RefreshFieldErrors();
            }
        }
    }

    public bool IsAccountActive
    {
        get => _isAccountActive;
        set => SetProperty(ref _isAccountActive, value);
    }

    public string FullNameError
    {
        get => _fullNameError;
        private set => SetProperty(ref _fullNameError, value);
    }

    public string UsernameError
    {
        get => _usernameError;
        private set => SetProperty(ref _usernameError, value);
    }

    public string EmailError
    {
        get => _emailError;
        private set => SetProperty(ref _emailError, value);
    }

    public string PhoneError
    {
        get => _phoneError;
        private set => SetProperty(ref _phoneError, value);
    }

    public string RoleError
    {
        get => _roleError;
        private set => SetProperty(ref _roleError, value);
    }

    public string BannerMessage
    {
        get => _bannerMessage;
        private set => SetProperty(ref _bannerMessage, value);
    }

    public ICommand SaveCommand => _saveCommand;

    public ICommand CancelCommand => _cancelCommand;

    private async Task SaveAsync()
    {
        _hasSubmittedOnce = true;
        BannerMessage = string.Empty;

        EditUserRequest request = BuildRequest();
        IReadOnlyDictionary<string, string> errors = _userManagementService.ValidateEditRequest(request);
        ApplyFieldErrors(errors);

        if (errors.Count > 0)
        {
            BannerMessage = "Please resolve the highlighted validation errors before saving changes.";
            return;
        }

        IsBusy = true;
        _saveCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();

        try
        {
            UserOperationResult result = await _userManagementService.UpdateUserAsync(request);
            if (result.IsSuccess && result.User is not null)
            {
                UpdatedUser = result.User;
                RequestClose?.Invoke(this, true);
                return;
            }

            if (result.FieldErrors.Count > 0)
            {
                ApplyFieldErrors(result.FieldErrors);
            }

            BannerMessage = result.Message;
        }
        catch (Exception)
        {
            BannerMessage = "Unable to update user account due to a system or connectivity error.";
        }
        finally
        {
            IsBusy = false;
            _saveCommand.RaiseCanExecuteChanged();
            _cancelCommand.RaiseCanExecuteChanged();
        }
    }

    private EditUserRequest BuildRequest() => new()
    {
        UserId = _userId,
        FullName = FullName,
        Username = Username,
        Email = Email,
        Phone = Phone,
        RoleId = SelectedRole?.RoleId ?? 0,
        IsActive = IsAccountActive
    };

    private void RefreshFieldErrors()
    {
        IReadOnlyDictionary<string, string> errors = _userManagementService.ValidateEditRequest(BuildRequest());
        ApplyFieldErrors(errors);
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> errors)
    {
        FullNameError = errors.GetValueOrDefault(nameof(EditUserRequest.FullName), string.Empty);
        UsernameError = errors.GetValueOrDefault(nameof(EditUserRequest.Username), string.Empty);
        EmailError = errors.GetValueOrDefault(nameof(EditUserRequest.Email), string.Empty);
        PhoneError = errors.GetValueOrDefault(nameof(EditUserRequest.Phone), string.Empty);
        RoleError = errors.GetValueOrDefault(nameof(EditUserRequest.RoleId), string.Empty);
    }
}
