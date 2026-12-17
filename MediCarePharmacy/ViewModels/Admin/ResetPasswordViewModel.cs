using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// ViewModel for the Administrator-only Reset Password modal dialog.
/// Requires fresh Administrator password confirmation and never displays existing passwords.
/// </summary>
public sealed class ResetPasswordViewModel : BaseViewModel
{
    private readonly IUserManagementService _userManagementService;
    private readonly IPasswordValidator _passwordValidator;
    private readonly uint _targetUserId;
    private readonly AsyncRelayCommand _resetPasswordCommand;
    private readonly RelayCommand _cancelCommand;

    private string _adminCurrentPassword = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmNewPassword = string.Empty;
    private bool _showPasswords;

    private string _adminPasswordError = string.Empty;
    private string _newPasswordError = string.Empty;
    private string _confirmNewPasswordError = string.Empty;
    private string _bannerMessage = string.Empty;
    private bool _hasSubmittedOnce;
    private bool _isMinimumLengthMet;
    private bool _isPolicyMet;
    private bool _isConfirmationMatched;

    public ResetPasswordViewModel(
        IUserManagementService userManagementService,
        User targetUser,
        IPasswordValidator? passwordValidator = null)
    {
        _userManagementService = userManagementService ?? throw new ArgumentNullException(nameof(userManagementService));
        ArgumentNullException.ThrowIfNull(targetUser);
        _passwordValidator = passwordValidator ?? new PasswordValidator();

        _targetUserId = targetUser.UserId;
        TargetFullName = targetUser.FullName;
        TargetUsername = targetUser.Username;
        TargetRoleName = targetUser.RoleName;

        PageTitle = "Reset User Password";
        PageSubtitle = $"Set a new password for {targetUser.FullName} (@{targetUser.Username})";

        _resetPasswordCommand = new AsyncRelayCommand(ResetPasswordAsync, () => !IsBusy && !ResetSucceeded);
        _cancelCommand = new RelayCommand(ExecuteCancel, () => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public event EventHandler? SensitiveInputsCleared;

    public string TargetFullName { get; }

    public string TargetUsername { get; }

    public string TargetRoleName { get; }

    public bool ResetSucceeded { get; private set; }

    public string CompletionMessage { get; private set; } = string.Empty;

    public string AdministratorCurrentPassword
    {
        get => _adminCurrentPassword;
        set
        {
            if (SetProperty(ref _adminCurrentPassword, value) && _hasSubmittedOnce)
            {
                RefreshFieldErrors();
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

    public string AdministratorPasswordError
    {
        get => _adminPasswordError;
        private set => SetProperty(ref _adminPasswordError, value);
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

    public bool IsConfirmationMatched
    {
        get => _isConfirmationMatched;
        private set => SetProperty(ref _isConfirmationMatched, value);
    }

    public string PasswordLengthHint =>
        $"{NewPassword.Length} / {PasswordValidator.MaximumLength} chars (minimum {PasswordValidator.MinimumLength}; passphrases & symbols supported)";

    public ICommand ResetPasswordCommand => _resetPasswordCommand;

    public ICommand CancelCommand => _cancelCommand;

    public void ClearSensitiveInputs()
    {
        _adminCurrentPassword = string.Empty;
        _newPassword = string.Empty;
        _confirmNewPassword = string.Empty;
        OnPropertyChanged(nameof(AdministratorCurrentPassword));
        OnPropertyChanged(nameof(NewPassword));
        OnPropertyChanged(nameof(ConfirmNewPassword));
        OnPropertyChanged(nameof(PasswordLengthHint));
        UpdateRequirementIndicators();
        SensitiveInputsCleared?.Invoke(this, EventArgs.Empty);
    }

    private async Task ResetPasswordAsync()
    {
        _hasSubmittedOnce = true;
        BannerMessage = string.Empty;

        AdminResetPasswordRequest request = BuildRequest();
        IReadOnlyDictionary<string, string> errors = _userManagementService.ValidateResetPassword(request);
        ApplyFieldErrors(errors);

        if (errors.Count > 0)
        {
            BannerMessage = "Please resolve the highlighted validation errors before resetting the password.";
            return;
        }

        IsBusy = true;
        _resetPasswordCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();

        try
        {
            PasswordOperationResult result = await _userManagementService.ResetUserPasswordAsync(request);
            if (result.IsSuccess)
            {
                ResetSucceeded = true;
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
            BannerMessage = "Unable to reset password due to a system or connectivity error.";
        }
        finally
        {
            ClearSensitiveInputs();
            IsBusy = false;
            _resetPasswordCommand.RaiseCanExecuteChanged();
            _cancelCommand.RaiseCanExecuteChanged();
        }
    }

    private void ExecuteCancel()
    {
        ClearSensitiveInputs();
        RequestClose?.Invoke(this, false);
    }

    private AdminResetPasswordRequest BuildRequest() => new()
    {
        TargetUserId = _targetUserId,
        TargetUsername = TargetUsername,
        AdministratorCurrentPassword = AdministratorCurrentPassword,
        NewPassword = NewPassword,
        ConfirmNewPassword = ConfirmNewPassword
    };

    private void RefreshFieldErrors()
    {
        IReadOnlyDictionary<string, string> errors = _userManagementService.ValidateResetPassword(BuildRequest());
        ApplyFieldErrors(errors);
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> errors)
    {
        AdministratorPasswordError = errors.GetValueOrDefault(nameof(AdminResetPasswordRequest.AdministratorCurrentPassword), string.Empty);
        NewPasswordError = errors.GetValueOrDefault(nameof(AdminResetPasswordRequest.NewPassword), string.Empty);
        ConfirmNewPasswordError = errors.GetValueOrDefault(nameof(AdminResetPasswordRequest.ConfirmNewPassword), string.Empty);
    }

    private void UpdateRequirementIndicators()
    {
        IsMinimumLengthMet = NewPassword.Length >= PasswordValidator.MinimumLength
            && NewPassword.Length <= PasswordValidator.MaximumLength;

        IsPolicyMet = _passwordValidator
            .ValidateNewPassword(NewPassword, TargetUsername)
            .IsValid;

        IsConfirmationMatched = !string.IsNullOrEmpty(NewPassword)
            && string.Equals(NewPassword, ConfirmNewPassword, StringComparison.Ordinal);
    }
}
