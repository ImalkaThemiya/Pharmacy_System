using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.ViewModels.Auth;

/// <summary>
/// ViewModel driving the staff login form without duplicating hashing or database logic.
/// Clears transient password values immediately after every submission and on close.
/// </summary>
public sealed class LoginViewModel : BaseViewModel
{
    private readonly IAuthenticationService _authenticationService;
    private readonly ISessionService _sessionService;
    private readonly AsyncRelayCommand _signInCommand;
    private readonly RelayCommand _cancelCommand;

    private string _username = string.Empty;
    private string _password = string.Empty;
    private bool _showPassword;
    private string _usernameError = string.Empty;
    private string _passwordError = string.Empty;
    private string _errorMessage = string.Empty;

    public LoginViewModel()
        : this(new AuthenticationService(), SessionService.Shared)
    {
    }

    public LoginViewModel(
        IAuthenticationService authenticationService,
        ISessionService sessionService)
    {
        _authenticationService = authenticationService ?? throw new ArgumentNullException(nameof(authenticationService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));

        PageTitle = "Welcome back";
        PageSubtitle = "Sign in to your MediCarePharmacy account";

        _signInCommand = new AsyncRelayCommand(SignInAsync, () => !IsBusy && !LoginSucceeded);
        _cancelCommand = new RelayCommand(ExecuteCancel, () => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public event EventHandler? SensitiveInputsCleared;

    public bool LoginSucceeded { get; private set; }

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value))
            {
                if (!string.IsNullOrEmpty(UsernameError) && !string.IsNullOrWhiteSpace(value))
                {
                    UsernameError = string.Empty;
                }

                if (!string.IsNullOrEmpty(ErrorMessage))
                {
                    ErrorMessage = string.Empty;
                }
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
                if (!string.IsNullOrEmpty(PasswordError) && !string.IsNullOrWhiteSpace(value))
                {
                    PasswordError = string.Empty;
                }

                if (!string.IsNullOrEmpty(ErrorMessage))
                {
                    ErrorMessage = string.Empty;
                }
            }
        }
    }

    public bool ShowPassword
    {
        get => _showPassword;
        set => SetProperty(ref _showPassword, value);
    }

    public string UsernameError
    {
        get => _usernameError;
        private set => SetProperty(ref _usernameError, value);
    }

    public string PasswordError
    {
        get => _passwordError;
        private set => SetProperty(ref _passwordError, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public ICommand SignInCommand => _signInCommand;

    public ICommand CancelCommand => _cancelCommand;

    public void ClearSensitiveInputs()
    {
        _password = string.Empty;
        OnPropertyChanged(nameof(Password));
        SensitiveInputsCleared?.Invoke(this, EventArgs.Empty);
    }

    private async Task SignInAsync()
    {
        UsernameError = string.Empty;
        PasswordError = string.Empty;
        ErrorMessage = string.Empty;

        bool hasErrors = false;

        if (string.IsNullOrWhiteSpace(Username))
        {
            UsernameError = "Username is required.";
            hasErrors = true;
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            PasswordError = "Password is required.";
            hasErrors = true;
        }

        if (hasErrors)
        {
            return;
        }

        string candidateUsername = Username.Trim();
        string candidatePassword = Password;

        IsBusy = true;
        _signInCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();

        try
        {
            AuthenticationResult result = await _authenticationService
                .AuthenticateAsync(candidateUsername, candidatePassword);

            if (result.IsSuccess && _sessionService.HasValidSession())
            {
                LoginSucceeded = true;
                RequestClose?.Invoke(this, true);
                return;
            }

            ErrorMessage = string.IsNullOrWhiteSpace(result.Message)
                ? "Unable to sign in. Please verify your credentials and try again."
                : result.Message;
        }
        catch (Exception)
        {
            ErrorMessage = "Unable to complete sign-in due to a system or database connectivity issue. Please try again.";
        }
        finally
        {
            ClearSensitiveInputs();
            IsBusy = false;
            _signInCommand.RaiseCanExecuteChanged();
            _cancelCommand.RaiseCanExecuteChanged();
        }
    }

    private void ExecuteCancel()
    {
        ClearSensitiveInputs();
        RequestClose?.Invoke(this, false);
    }
}
