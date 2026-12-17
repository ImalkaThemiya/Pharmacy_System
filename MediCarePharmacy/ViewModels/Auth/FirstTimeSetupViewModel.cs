using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.ViewModels.Auth;

/// <summary>
/// ViewModel for the first-time Administrator provisioning window.
/// </summary>
public sealed class FirstTimeSetupViewModel : BaseViewModel
{
    private readonly IAdministratorSetupService _setupService;
    private readonly IPasswordValidator _passwordValidator;
    private readonly AsyncRelayCommand _createAdministratorCommand;
    private readonly RelayCommand _cancelCommand;

    private string _fullName = string.Empty;
    private string _username = string.Empty;
    private string _email = string.Empty;
    private string _phone = string.Empty;
    private string _password = string.Empty;
    private string _confirmPassword = string.Empty;
    private bool _showPassword;

    private string _fullNameError = string.Empty;
    private string _usernameError = string.Empty;
    private string _emailError = string.Empty;
    private string _phoneError = string.Empty;
    private string _passwordError = string.Empty;
    private string _confirmPasswordError = string.Empty;

    private string _bannerMessage = string.Empty;
    private bool _isErrorBanner;
    private bool _isSuccessBanner;
    private bool _hasSubmittedOnce;
    private bool _isMinimumLengthMet;
    private bool _isPasswordPolicyMet;
    private bool _isConfirmationMatched;

    public FirstTimeSetupViewModel()
        : this(new AdministratorSetupService(), new PasswordValidator())
    {
    }

    public FirstTimeSetupViewModel(
        IAdministratorSetupService setupService,
        IPasswordValidator passwordValidator)
    {
        _setupService = setupService ?? throw new ArgumentNullException(nameof(setupService));
        _passwordValidator = passwordValidator ?? throw new ArgumentNullException(nameof(passwordValidator));

        PageTitle = "First-Time Administrator Setup";
        PageSubtitle = "Create the initial Administrator account before signing in to MediCarePharmacy";

        _createAdministratorCommand = new AsyncRelayCommand(CreateAdministratorAsync, () => !IsBusy && !SetupCompleted);
        _cancelCommand = new RelayCommand(ExecuteCancel, () => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public event EventHandler? SensitiveInputsCleared;

    public bool SetupCompleted { get; private set; }

    public string CompletionMessage { get; private set; } = string.Empty;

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
            if (SetProperty(ref _username, value))
            {
                UpdatePasswordRequirementIndicators();
                if (_hasSubmittedOnce)
                {
                    RefreshFieldErrors();
                }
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

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
            {
                UpdatePasswordRequirementIndicators();
                OnPropertyChanged(nameof(PasswordLengthHint));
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
            if (SetProperty(ref _confirmPassword, value))
            {
                UpdatePasswordRequirementIndicators();
                if (_hasSubmittedOnce)
                {
                    RefreshFieldErrors();
                }
            }
        }
    }

    public bool ShowPassword
    {
        get => _showPassword;
        set => SetProperty(ref _showPassword, value);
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

    public bool IsMinimumLengthMet
    {
        get => _isMinimumLengthMet;
        private set => SetProperty(ref _isMinimumLengthMet, value);
    }

    public bool IsPasswordPolicyMet
    {
        get => _isPasswordPolicyMet;
        private set => SetProperty(ref _isPasswordPolicyMet, value);
    }

    public bool IsConfirmationMatched
    {
        get => _isConfirmationMatched;
        private set => SetProperty(ref _isConfirmationMatched, value);
    }

    public string PasswordLengthHint =>
        $"{Password.Length} / {PasswordValidator.MaximumLength} characters (minimum {PasswordValidator.MinimumLength}; passphrases and symbols supported)";

    public ICommand CreateAdministratorCommand => _createAdministratorCommand;

    public ICommand CancelCommand => _cancelCommand;

    public void ClearSensitiveInputs()
    {
        _password = string.Empty;
        _confirmPassword = string.Empty;
        OnPropertyChanged(nameof(Password));
        OnPropertyChanged(nameof(ConfirmPassword));
        OnPropertyChanged(nameof(PasswordLengthHint));
        UpdatePasswordRequirementIndicators();
        SensitiveInputsCleared?.Invoke(this, EventArgs.Empty);
    }

    private async Task CreateAdministratorAsync()
    {
        _hasSubmittedOnce = true;
        ClearBanner();

        AdministratorSetupRequest request = BuildRequest();
        IReadOnlyDictionary<string, string> validationErrors = _setupService.ValidateSetupRequest(request);
        ApplyFieldErrors(validationErrors);

        if (validationErrors.Count > 0)
        {
            SetErrorBanner("Please resolve the highlighted validation errors before submitting.");
            return;
        }

        IsBusy = true;
        _createAdministratorCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();

        try
        {
            AdministratorSetupResult result = await _setupService
                .ProvisionFirstAdministratorAsync(request);

            if (result.IsSuccess && result.CreatedUser is not null)
            {
                SetupCompleted = true;
                CompletionMessage = result.Message;
                ApplyFieldErrors(new Dictionary<string, string>());
                ClearSensitiveInputs();
                SetSuccessBanner(result.Message);
                RequestClose?.Invoke(this, true);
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
            SetErrorBanner("An unexpected error occurred while creating the Administrator account.");
        }
        finally
        {
            IsBusy = false;
            _createAdministratorCommand.RaiseCanExecuteChanged();
            _cancelCommand.RaiseCanExecuteChanged();
        }
    }

    private void ExecuteCancel()
    {
        ClearSensitiveInputs();
        RequestClose?.Invoke(this, false);
    }

    private AdministratorSetupRequest BuildRequest() => new()
    {
        FullName = FullName,
        Username = Username,
        Email = Email,
        Phone = Phone,
        Password = Password,
        ConfirmPassword = ConfirmPassword
    };

    private void RefreshFieldErrors()
    {
        IReadOnlyDictionary<string, string> errors = _setupService.ValidateSetupRequest(BuildRequest());
        ApplyFieldErrors(errors);
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> errors)
    {
        FullNameError = errors.GetValueOrDefault(nameof(AdministratorSetupRequest.FullName), string.Empty);
        UsernameError = errors.GetValueOrDefault(nameof(AdministratorSetupRequest.Username), string.Empty);
        EmailError = errors.GetValueOrDefault(nameof(AdministratorSetupRequest.Email), string.Empty);
        PhoneError = errors.GetValueOrDefault(nameof(AdministratorSetupRequest.Phone), string.Empty);
        PasswordError = errors.GetValueOrDefault(nameof(AdministratorSetupRequest.Password), string.Empty);
        ConfirmPasswordError = errors.GetValueOrDefault(nameof(AdministratorSetupRequest.ConfirmPassword), string.Empty);
    }

    private void UpdatePasswordRequirementIndicators()
    {
        IsMinimumLengthMet = Password.Length >= PasswordValidator.MinimumLength
            && Password.Length <= PasswordValidator.MaximumLength;

        PasswordValidationResult policyResult = _passwordValidator.ValidateNewPassword(Password, Username);
        IsPasswordPolicyMet = policyResult.IsValid;

        IsConfirmationMatched = !string.IsNullOrEmpty(Password)
            && string.Equals(Password, ConfirmPassword, StringComparison.Ordinal);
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
