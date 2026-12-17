using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Auth;

namespace MediCarePharmacy.Views.Auth;

/// <summary>
/// Interaction logic for LoginWindow.xaml.
/// Synchronizes WPF PasswordBox input and clears sensitive fields on submission and close.
/// </summary>
public partial class LoginWindow : Window
{
    private readonly LoginViewModel _viewModel;
    private bool _isSyncingPassword;

    public LoginWindow()
        : this(new LoginViewModel())
    {
    }

    public LoginWindow(LoginViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _viewModel.RequestClose += OnRequestClose;
        _viewModel.SensitiveInputsCleared += OnSensitiveInputsCleared;

        DataContext = _viewModel;
        Loaded += OnLoaded;
    }

    public LoginViewModel ViewModel => _viewModel;

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.RequestClose -= OnRequestClose;
        _viewModel.SensitiveInputsCleared -= OnSensitiveInputsCleared;

        ClearPasswordInputs();
        _viewModel.ClearSensitiveInputs();

        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UsernameTextBox.Focus();
    }

    private void OnRequestClose(object? sender, bool dialogResult)
    {
        DialogResult = dialogResult;
        Close();
    }

    private void OnSensitiveInputsCleared(object? sender, EventArgs e)
    {
        ClearPasswordInputs();
    }

    private void ClearPasswordInputs()
    {
        _isSyncingPassword = true;
        try
        {
            PasswordBoxInput.Clear();
            PasswordTextInput.Clear();
        }
        finally
        {
            _isSyncingPassword = false;
        }
    }

    private void PasswordBoxInput_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncingPassword)
        {
            return;
        }

        _isSyncingPassword = true;
        try
        {
            _viewModel.Password = PasswordBoxInput.Password;
        }
        finally
        {
            _isSyncingPassword = false;
        }
    }

    private void PasswordTextInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncingPassword)
        {
            return;
        }

        _isSyncingPassword = true;
        try
        {
            if (!string.Equals(PasswordBoxInput.Password, PasswordTextInput.Text, StringComparison.Ordinal))
            {
                PasswordBoxInput.Password = PasswordTextInput.Text;
            }
        }
        finally
        {
            _isSyncingPassword = false;
        }
    }
}
