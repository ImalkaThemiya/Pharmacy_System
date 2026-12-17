using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// ViewModel for the Add User modal dialog.
/// </summary>
public sealed class AddUserViewModel : BaseViewModel
{
    private readonly IUserManagementService _userManagementService;
    private readonly IPasswordValidator _passwordValidator;
    private readonly AsyncRelayCommand _saveCommand;
    private readonly RelayCommand _cancelCommand;

    private string _fullName = string.Empty;
    private string _username = string.Empty;
    private string _email = string.Empty;
    private string _phone = string.Empty;
    private Role? _selectedRole;
    private string _password = string.Empty;
    private string _confirmPassword = string.Empty;
    private bool _showPassword;
    private bool _isAccountActive = true;

    private string _fullNameError = string.Empty;
    private string _usernameError = string.Empty;
    private string _emailError = string.Empty;
    private string _phoneError = string.Empty;
    private string _roleError = string.Empty;
    private string _passwordError = string.Empty;
    private string _confirmPasswordError = string.Empty;
    private string _bannerMessage = string.Empty;
    private bool _hasSubmittedOnce;

    public AddUserViewModel(
        IUserManagementService userManagementService,
        IReadOnlyList<Role> activeRoles,
        IPasswordValidator? passwordValidator = null)
    {
        _userManagementService = userManagementService ?? throw new ArgumentNullException(nameof(userManagementService));
        _passwordValidator = passwordValidator ?? new PasswordValidator();
        ArgumentNullException.ThrowIfNull(activeRoles);

        PageTitle = "Add New User";
        PageSubtitle = "Create a new staff account with a salted PBKDF2-SHA256 password hash";

        ActiveRoles = new ObservableCollection<Role>(activeRoles.Where(r => r.IsActive));
        _selectedRole = ActiveRoles.FirstOrDefault(r =>
                string.Equals(r.RoleName, SystemRoleNames.Cashier, StringComparison.OrdinalIgnoreCase))
            ?? ActiveRoles.FirstOrDefault();

        _saveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
        _cancelCommand = new RelayCommand(ExecuteCancel, () => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public event EventHandler? SensitiveInputsCleared;

    public ObservableCollection<Role> ActiveRoles { get; }

    public User? CreatedUser { get; private set; }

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

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
            {
                OnPropertyChanged(nameof(PasswordHint));
                if (_hasSubmittedOnce)
                {
                    RefreshFieldErrors();
                }
            }
        }
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set
        {
            if (SetProperty(ref _confirmPassword, value) && _hasSubmittedOnce)
            {
                RefreshFieldErrors();
            }
        }
    }

    public bool ShowPassword
    {
        get => _showPassword;
        set => SetProperty(ref _showPassword, value);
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

    public string PasswordError
    {
        get => _passwordError;
        private set => SetProperty(ref _passwordError, value);
    }

    public string ConfirmPasswordError
    {
        get => _confirmPasswordError;
        private set => SetProperty(ref _confirmPasswordError, value);
    }

    public string BannerMessage
    {
        get => _bannerMessage;
        private set => SetProperty(ref _bannerMessage, value);
    }

    public string PasswordHint =>
        $"{Password.Length} / {PasswordValidator.MaximumLength} chars (minimum {PasswordValidator.MinimumLength}; passphrases & symbols supported)";

    public ICommand SaveCommand => _saveCommand;

    public ICommand CancelCommand => _cancelCommand;

    public void ClearSensitiveInputs()
    {
        _password = string.Empty;
        _confirmPassword = string.Empty;
        OnPropertyChanged(nameof(Password));
        OnPropertyChanged(nameof(ConfirmPassword));
        OnPropertyChanged(nameof(PasswordHint));
        SensitiveInputsCleared?.Invoke(this, EventArgs.Empty);
    }

    private async Task SaveAsync()
    {
        _hasSubmittedOnce = true;
        BannerMessage = string.Empty;

        CreateUserRequest request = BuildRequest();
        IReadOnlyDictionary<string, string> errors = _userManagementService.ValidateCreateRequest(request);
        ApplyFieldErrors(errors);

        if (errors.Count > 0)
        {
            BannerMessage = "Please resolve the highlighted validation errors before creating the account.";
            return;
        }

        IsBusy = true;
        _saveCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();

        try
        {
            UserOperationResult result = await _userManagementService.CreateUserAsync(request);
            if (result.IsSuccess && result.User is not null)
            {
                CreatedUser = result.User;
                ClearSensitiveInputs();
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
            BannerMessage = "Unable to create user account due to a system or connectivity error.";
        }
        finally
        {
            IsBusy = false;
            _saveCommand.RaiseCanExecuteChanged();
            _cancelCommand.RaiseCanExecuteChanged();
        }
    }

    private void ExecuteCancel()
    {
        ClearSensitiveInputs();
        RequestClose?.Invoke(this, false);
    }

    private CreateUserRequest BuildRequest() => new()
    {
        FullName = FullName,
        Username = Username,
        Email = Email,
        Phone = Phone,
        RoleId = SelectedRole?.RoleId ?? 0,
        Password = Password,
        ConfirmPassword = ConfirmPassword,
        IsActive = IsAccountActive
    };

    private void RefreshFieldErrors()
    {
        IReadOnlyDictionary<string, string> errors = _userManagementService.ValidateCreateRequest(BuildRequest());
        ApplyFieldErrors(errors);
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> errors)
    {
        FullNameError = errors.GetValueOrDefault(nameof(CreateUserRequest.FullName), string.Empty);
        UsernameError = errors.GetValueOrDefault(nameof(CreateUserRequest.Username), string.Empty);
        EmailError = errors.GetValueOrDefault(nameof(CreateUserRequest.Email), string.Empty);
        PhoneError = errors.GetValueOrDefault(nameof(CreateUserRequest.Phone), string.Empty);
        RoleError = errors.GetValueOrDefault(nameof(CreateUserRequest.RoleId), string.Empty);
        PasswordError = errors.GetValueOrDefault(nameof(CreateUserRequest.Password), string.Empty);
        ConfirmPasswordError = errors.GetValueOrDefault(nameof(CreateUserRequest.ConfirmPassword), string.Empty);
    }
}
