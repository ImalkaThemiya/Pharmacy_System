using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Admin;

namespace MediCarePharmacy.Views.Admin;

/// <summary>
/// Modal dialog for creating a new staff account with PBKDF2-SHA256 hashing.
/// </summary>
public partial class AddUserWindow : Window
{
    private readonly AddUserViewModel _viewModel;
    private bool _isSyncingPassword;

    public AddUserWindow(AddUserViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _viewModel.RequestClose += OnRequestClose;
        _viewModel.SensitiveInputsCleared += OnSensitiveInputsCleared;

        DataContext = _viewModel;
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.RequestClose -= OnRequestClose;
        _viewModel.SensitiveInputsCleared -= OnSensitiveInputsCleared;

        ClearPasswordInputs();
        _viewModel.ClearSensitiveInputs();

        base.OnClosed(e);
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
            ConfirmPasswordBoxInput.Clear();
            PasswordTextInput.Clear();
            ConfirmPasswordTextInput.Clear();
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

    private void ConfirmPasswordBoxInput_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncingPassword)
        {
            return;
        }

        _isSyncingPassword = true;
        try
        {
            _viewModel.ConfirmPassword = ConfirmPasswordBoxInput.Password;
        }
        finally
        {
            _isSyncingPassword = false;
        }
    }

    private void ConfirmPasswordTextInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncingPassword)
        {
            return;
        }

        _isSyncingPassword = true;
        try
        {
            if (!string.Equals(ConfirmPasswordBoxInput.Password, ConfirmPasswordTextInput.Text, StringComparison.Ordinal))
            {
                ConfirmPasswordBoxInput.Password = ConfirmPasswordTextInput.Text;
            }
        }
        finally
        {
            _isSyncingPassword = false;
        }
    }
}
