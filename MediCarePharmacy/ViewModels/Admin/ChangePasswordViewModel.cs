using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// ViewModel for the self-service Change Password dialog.
/// Clears all transient password strings immediately after submission and on window close.
/// </summary>
public sealed class ChangePasswordViewModel : BaseViewModel
{
    private readonly IUserProfileService _profileService;
    private readonly IPasswordValidator _passwordValidator;
    private readonly ISessionService _sessionService;
    private readonly AsyncRelayCommand _savePasswordCommand;
    private readonly RelayCommand _cancelCommand;

    private string _currentPassword = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmNewPassword = string.Empty;
    private bool _showPasswords;

    private string _currentPasswordError = string.Empty;
    private string _newPasswordError = string.Empty;
    private string _confirmNewPasswordError = string.Empty;
    private string _bannerMessage = string.Empty;
    private bool _hasSubmittedOnce;
    private bool _isMinimumLengthMet;
    private bool _isPolicyMet;
    private bool _isDifferentFromCurrent;
    private bool _isConfirmationMatched;

    public ChangePasswordViewModel()
        : this(new UserProfileService(), new PasswordValidator(), SessionService.Shared)
    {
    }

    public ChangePasswordViewModel(
        IUserProfileService profileService,
        IPasswordValidator passwordValidator,
        ISessionService sessionService)
    {
        _profileService = profileService ?? throw new ArgumentNullException(nameof(profileService));
        _passwordValidator = passwordValidator ?? throw new ArgumentNullException(nameof(passwordValidator));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));

        PageTitle = "Change Password";
        PageSubtitle = "Update your password using PBKDF2-SHA256 verification (requires re-sign-in)";

        _savePasswordCommand = new AsyncRelayCommand(SavePasswordAsync, () => !IsBusy && !PasswordChanged);
        _cancelCommand = new RelayCommand(ExecuteCancel, () => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public event EventHandler? SensitiveInputsCleared;

    public bool PasswordChanged { get; private set; }

    public string CompletionMessage { get; private set; } = string.Empty;

    public string CurrentPassword
    {
        get => _currentPassword;
        set
        {
            if (SetProperty(ref _currentPassword, value))
            {
                UpdateRequirementIndicators();
                if (_hasSubmittedOnce)
                {
                    RefreshFieldErrors();
                }
            }
        }
    }

    public string NewPassword
    {
        get => _newPassword;
        set
        {
            if (SetProperty(ref _newPassword, value))
            {
                UpdateRequirementIndicators();
                OnPropertyChanged(nameof(PasswordLengthHint));
                if (_hasSubmittedOnce)
                {
                    RefreshFieldErrors();
                }
            }
        }
    }

    public string ConfirmNewPassword
    {
        get => _confirmNewPassword;
        set
        {
            if (SetProperty(ref _confirmNewPassword, value))
            {
                UpdateRequirementIndicators();
                if (_hasSubmittedOnce)
                {
                    RefreshFieldErrors();
                }
            }
        }
    }

    public bool ShowPasswords
    {
        get => _showPasswords;
        set => SetProperty(ref _showPasswords, value);
    }

    public string CurrentPasswordError
    {
        get => _currentPasswordError;
        private set => SetProperty(ref _currentPasswordError, value);
    }

    public string NewPasswordError
    {
        get => _newPasswordError;
        private set => SetProperty(ref _newPasswordError, value);
    }

    public string ConfirmNewPasswordError
    {
        get => _confirmNewPasswordError;
        private set => SetProperty(ref _confirmNewPasswordError, value);
    }

    public string BannerMessage
    {
        get => _bannerMessage;
        private set => SetProperty(ref _bannerMessage, value);
    }

    public bool IsMinimumLengthMet
    {
        get => _isMinimumLengthMet;
        private set => SetProperty(ref _isMinimumLengthMet, value);
    }

    public bool IsPolicyMet
    {
        get => _isPolicyMet;
        private set => SetProperty(ref _isPolicyMet, value);
    }

    public bool IsDifferentFromCurrent
    {
        get => _isDifferentFromCurrent;
        private set => SetProperty(ref _isDifferentFromCurrent, value);
    }

    public bool IsConfirmationMatched
    {
        get => _isConfirmationMatched;
        private set => SetProperty(ref _isConfirmationMatched, value);
    }

    public string PasswordLengthHint =>
        $"{NewPassword.Length} / {PasswordValidator.MaximumLength} chars (minimum {PasswordValidator.MinimumLength}; passphrases & symbols supported)";

    public ICommand SavePasswordCommand => _savePasswordCommand;

    public ICommand CancelCommand => _cancelCommand;

    public void ClearSensitiveInputs()
    {
        _currentPassword = string.Empty;
        _newPassword = string.Empty;
        _confirmNewPassword = string.Empty;
        OnPropertyChanged(nameof(CurrentPassword));
        OnPropertyChanged(nameof(NewPassword));
        OnPropertyChanged(nameof(ConfirmNewPassword));
        OnPropertyChanged(nameof(PasswordLengthHint));
        UpdateRequirementIndicators();
        SensitiveInputsCleared?.Invoke(this, EventArgs.Empty);
    }

    private async Task SavePasswordAsync()
    {
        _hasSubmittedOnce = true;
        BannerMessage = string.Empty;

        ChangePasswordRequest request = BuildRequest();
        IReadOnlyDictionary<string, string> errors = _profileService.ValidateChangePassword(
            request,
            _sessionService.Username);
        ApplyFieldErrors(errors);

        if (errors.Count > 0)
        {
            BannerMessage = "Please resolve the highlighted validation errors before saving your password.";
            return;
        }

        IsBusy = true;
        _savePasswordCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();

        try
        {
            PasswordOperationResult result = await _profileService.ChangeOwnPasswordAsync(request);
            if (result.IsSuccess)
            {
                PasswordChanged = true;
                CompletionMessage = result.Message;
                ApplyFieldErrors(new Dictionary<string, string>());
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
            BannerMessage = "Unable to change password due to a system or connectivity error.";
        }
        finally
        {
            ClearSensitiveInputs();
            IsBusy = false;
            _savePasswordCommand.RaiseCanExecuteChanged();
            _cancelCommand.RaiseCanExecuteChanged();
        }
    }

    private void ExecuteCancel()
    {
        ClearSensitiveInputs();
        RequestClose?.Invoke(this, false);
    }

    private ChangePasswordRequest BuildRequest() => new()
    {
        CurrentPassword = CurrentPassword,
        NewPassword = NewPassword,
        ConfirmNewPassword = ConfirmNewPassword
    };

    private void RefreshFieldErrors()
    {
        IReadOnlyDictionary<string, string> errors = _profileService.ValidateChangePassword(
            BuildRequest(),
            _sessionService.Username);
        ApplyFieldErrors(errors);
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> errors)
    {
        CurrentPasswordError = errors.GetValueOrDefault(nameof(ChangePasswordRequest.CurrentPassword), string.Empty);
        NewPasswordError = errors.GetValueOrDefault(nameof(ChangePasswordRequest.NewPassword), string.Empty);
        ConfirmNewPasswordError = errors.GetValueOrDefault(nameof(ChangePasswordRequest.ConfirmNewPassword), string.Empty);
    }

    private void UpdateRequirementIndicators()
    {
        IsMinimumLengthMet = NewPassword.Length >= PasswordValidator.MinimumLength
            && NewPassword.Length <= PasswordValidator.MaximumLength;

        IsPolicyMet = _passwordValidator
            .ValidateNewPassword(NewPassword, _sessionService.Username)
            .IsValid;

        IsDifferentFromCurrent = !string.IsNullOrEmpty(NewPassword)
            && !string.Equals(CurrentPassword, NewPassword, StringComparison.Ordinal);

        IsConfirmationMatched = !string.IsNullOrEmpty(NewPassword)
            && string.Equals(NewPassword, ConfirmNewPassword, StringComparison.Ordinal);
    }
}
