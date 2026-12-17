using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Admin;

namespace MediCarePharmacy.Views.Admin;

/// <summary>
/// Modal dialog for Administrator-only password resets.
/// </summary>
public partial class ResetPasswordWindow : Window
{
    private readonly ResetPasswordViewModel _viewModel;
    private bool _isSyncingPassword;

    public ResetPasswordWindow(ResetPasswordViewModel viewModel)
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
            AdminPasswordBox.Clear();
            NewPasswordBox.Clear();
            ConfirmPasswordBox.Clear();
            AdminPasswordText.Clear();
            NewPasswordText.Clear();
            ConfirmPasswordText.Clear();
        }
        finally
        {
            _isSyncingPassword = false;
        }
    }

    private void AdminPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        SyncFromBox(() => _viewModel.AdministratorCurrentPassword = AdminPasswordBox.Password);
    }

    private void AdminPasswordText_TextChanged(object sender, TextChangedEventArgs e)
    {
        SyncFromText(AdminPasswordBox, AdminPasswordText.Text);
    }

    private void NewPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        SyncFromBox(() => _viewModel.NewPassword = NewPasswordBox.Password);
    }

    private void NewPasswordText_TextChanged(object sender, TextChangedEventArgs e)
    {
        SyncFromText(NewPasswordBox, NewPasswordText.Text);
    }

    private void ConfirmPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        SyncFromBox(() => _viewModel.ConfirmNewPassword = ConfirmPasswordBox.Password);
    }

    private void ConfirmPasswordText_TextChanged(object sender, TextChangedEventArgs e)
    {
        SyncFromText(ConfirmPasswordBox, ConfirmPasswordText.Text);
    }

    private void SyncFromBox(Action apply)
    {
        if (_isSyncingPassword)
        {
            return;
        }

        _isSyncingPassword = true;
        try
        {
            apply();
        }
        finally
        {
            _isSyncingPassword = false;
        }
    }

    private void SyncFromText(PasswordBox targetBox, string text)
    {
        if (_isSyncingPassword)
        {
            return;
        }

        _isSyncingPassword = true;
        try
        {
            if (!string.Equals(targetBox.Password, text, StringComparison.Ordinal))
            {
                targetBox.Password = text;
            }
        }
        finally
        {
            _isSyncingPassword = false;
        }
    }
}
