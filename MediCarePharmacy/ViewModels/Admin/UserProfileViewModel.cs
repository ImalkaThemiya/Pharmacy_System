using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// ViewModel for the self-service My Profile screen (accessible to Administrator, Pharmacist, and Cashier).
/// </summary>
public sealed class UserProfileViewModel : BaseViewModel
{
    private readonly IUserProfileService _profileService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IUserDialogService _userDialogService;
    private readonly IDialogService _dialogService;
    private readonly AsyncRelayCommand _saveProfileCommand;
    private readonly RelayCommand _changePasswordCommand;
    private readonly AsyncRelayCommand _refreshCommand;

    private string _fullName = string.Empty;
    private string _username = string.Empty;
    private string _email = string.Empty;
    private string _phone = string.Empty;
    private string _roleName = string.Empty;
    private string _statusLabel = "Active";
    private string _statusBadgeType = "Success";
    private string _createdAtDisplay = "—";
    private string _lastLoginDisplay = "Never signed in";
    private string _initials = "--";

    private string _fullNameError = string.Empty;
    private string _emailError = string.Empty;
    private string _phoneError = string.Empty;
    private string _bannerMessage = string.Empty;
    private bool _isErrorBanner;
    private bool _isSuccessBanner;
    private bool _hasSubmittedOnce;

    public UserProfileViewModel()
        : this(
            new UserProfileService(),
            AuthorizationService.Shared,
            new UserDialogService(),
            new DialogService())
    {
    }

    public UserProfileViewModel(
        IUserProfileService profileService,
        IAuthorizationService authorizationService,
        IUserDialogService userDialogService,
        IDialogService dialogService)
    {
        _profileService = profileService ?? throw new ArgumentNullException(nameof(profileService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _userDialogService = userDialogService ?? throw new ArgumentNullException(nameof(userDialogService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

        PageTitle = "My Profile";
        PageSubtitle = "View your account details, update personal contact information, and manage your password";

        _saveProfileCommand = new AsyncRelayCommand(SaveProfileAsync, () => CanManageOwnProfile && !IsBusy);
        _changePasswordCommand = new RelayCommand(ExecuteChangePassword, () => CanManageOwnProfile && !IsBusy);
        _refreshCommand = new AsyncRelayCommand(() => InitializeAsync(), () => CanManageOwnProfile && !IsBusy);
    }

    public bool CanManageOwnProfile => _authorizationService.HasPermission(Permission.ManageOwnProfile);

    public string FullName
    {
        get => _fullName;
        set
        {
            if (SetProperty(ref _fullName, value))
            {
                Initials = ComputeInitials(value, Username);
                if (_hasSubmittedOnce)
                {
                    RefreshFieldErrors();
                }
            }
        }
    }

    public string Username
    {
        get => _username;
        private set => SetProperty(ref _username, value);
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

    public string RoleName
    {
        get => _roleName;
        private set => SetProperty(ref _roleName, value);
    }

    public string StatusLabel
    {
        get => _statusLabel;
        private set => SetProperty(ref _statusLabel, value);
    }

    public string StatusBadgeType
    {
        get => _statusBadgeType;
        private set => SetProperty(ref _statusBadgeType, value);
    }

    public string CreatedAtDisplay
    {
        get => _createdAtDisplay;
        private set => SetProperty(ref _createdAtDisplay, value);
    }

    public string LastLoginDisplay
    {
        get => _lastLoginDisplay;
        private set => SetProperty(ref _lastLoginDisplay, value);
    }

    public string Initials
    {
        get => _initials;
        private set => SetProperty(ref _initials, value);
    }

    public string FullNameError
    {
        get => _fullNameError;
        private set => SetProperty(ref _fullNameError, value);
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

    public ICommand SaveProfileCommand => _saveProfileCommand;

    public ICommand ChangePasswordCommand => _changePasswordCommand;

    public ICommand RefreshCommand => _refreshCommand;

    public async Task InitializeAsync()
    {
        if (!CanManageOwnProfile)
        {
            SetErrorBanner(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        IsBusy = true;
        RaiseCommandStates();

        try
        {
            UserOperationResult result = await _profileService.GetCurrentProfileAsync();
            if (result.IsSuccess && result.User is not null)
            {
                ApplyUser(result.User);
                if (IsErrorBanner)
                {
                    ClearBanner();
                }

                return;
            }

            SetErrorBanner(result.Message);
        }
        catch (Exception)
        {
            SetErrorBanner("Unable to load your profile right now. Please check database connectivity.");
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private async Task SaveProfileAsync()
    {
        if (!CanManageOwnProfile)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        _hasSubmittedOnce = true;
        ClearBanner();

        UpdateOwnProfileRequest request = BuildProfileRequest();
        IReadOnlyDictionary<string, string> errors = _profileService.ValidateProfileUpdate(request);
        ApplyFieldErrors(errors);

        if (errors.Count > 0)
        {
            SetErrorBanner("Please correct the highlighted fields before saving changes.");
            return;
        }

        IsBusy = true;
        RaiseCommandStates();

        try
        {
            UserOperationResult result = await _profileService.UpdateOwnProfileAsync(request);
            if (result.IsSuccess && result.User is not null)
            {
                ApplyUser(result.User);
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
            SetErrorBanner("Unable to save profile changes due to a system or connectivity error.");
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private void ExecuteChangePassword()
    {
        if (!CanManageOwnProfile)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        _userDialogService.ShowChangePasswordDialog();
    }

    private UpdateOwnProfileRequest BuildProfileRequest() => new()
    {
        FullName = FullName,
        Email = Email,
        Phone = Phone
    };

    private void RefreshFieldErrors()
    {
        IReadOnlyDictionary<string, string> errors = _profileService.ValidateProfileUpdate(BuildProfileRequest());
        ApplyFieldErrors(errors);
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> errors)
    {
        FullNameError = errors.GetValueOrDefault(nameof(UpdateOwnProfileRequest.FullName), string.Empty);
        EmailError = errors.GetValueOrDefault(nameof(UpdateOwnProfileRequest.Email), string.Empty);
        PhoneError = errors.GetValueOrDefault(nameof(UpdateOwnProfileRequest.Phone), string.Empty);
    }

    private void ApplyUser(User user)
    {
        _fullName = user.FullName;
        _username = user.Username;
        _email = user.Email ?? string.Empty;
        _phone = user.Phone ?? string.Empty;
        _roleName = user.RoleName;
        _statusLabel = user.IsActive ? "Active" : "Inactive";
        _statusBadgeType = user.IsActive ? "Success" : "Neutral";
        _createdAtDisplay = user.CreatedAt.ToString("yyyy-MM-dd HH:mm");
        _lastLoginDisplay = user.LastLoginAt.HasValue
            ? user.LastLoginAt.Value.ToString("yyyy-MM-dd HH:mm")
            : "Never signed in";
        _initials = ComputeInitials(user.FullName, user.Username);

        OnPropertyChanged(nameof(FullName));
        OnPropertyChanged(nameof(Username));
        OnPropertyChanged(nameof(Email));
        OnPropertyChanged(nameof(Phone));
        OnPropertyChanged(nameof(RoleName));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusBadgeType));
        OnPropertyChanged(nameof(CreatedAtDisplay));
        OnPropertyChanged(nameof(LastLoginDisplay));
        OnPropertyChanged(nameof(Initials));
    }

    private static string ComputeInitials(string? fullName, string? username)
    {
        if (!string.IsNullOrWhiteSpace(fullName))
        {
            string[] parts = fullName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (parts.Length >= 2)
            {
                return string.Create(2, (parts[0][0], parts[^1][0]), static (span, chars) =>
                {
                    span[0] = char.ToUpperInvariant(chars.Item1);
                    span[1] = char.ToUpperInvariant(chars.Item2);
                });
            }

            if (parts.Length == 1 && parts[0].Length >= 2)
            {
                return parts[0][..2].ToUpperInvariant();
            }

            if (parts.Length == 1)
            {
                return parts[0].ToUpperInvariant();
            }
        }

        if (!string.IsNullOrWhiteSpace(username))
        {
            string trimmed = username.Trim();
            return trimmed.Length >= 2 ? trimmed[..2].ToUpperInvariant() : trimmed.ToUpperInvariant();
        }

        return "--";
    }

    private void RaiseCommandStates()
    {
        _saveProfileCommand.RaiseCanExecuteChanged();
        _changePasswordCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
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
