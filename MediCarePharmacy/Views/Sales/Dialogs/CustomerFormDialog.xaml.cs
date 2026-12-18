using System.ComponentModel;
using System.Windows;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Views.Sales.Dialogs;

public partial class CustomerFormDialog : Window
{
    private readonly CustomerFormViewModel _viewModel;
    private readonly IDialogService _dialogService;
    private bool _allowCloseWithoutPrompt;

    public CustomerFormDialog(CustomerFormViewModel viewModel, IDialogService? dialogService = null)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _dialogService = dialogService ?? new DialogService();
        DataContext = _viewModel;

        _viewModel.RequestClose += OnRequestClose;
        Closing += OnDialogClosing;
    }

    private void OnRequestClose(object? sender, bool dialogResult)
    {
        if (dialogResult)
        {
            _allowCloseWithoutPrompt = true;
            DialogResult = true;
            Close();
            return;
        }

        if (!ConfirmDiscardIfDirty())
        {
            return;
        }

        _allowCloseWithoutPrompt = true;
        DialogResult = false;
        Close();
    }

    private void OnDialogClosing(object? sender, CancelEventArgs e)
    {
        if (_allowCloseWithoutPrompt)
        {
            return;
        }

        if (_viewModel.IsBusy)
        {
            e.Cancel = true;
            return;
        }

        if (!ConfirmDiscardIfDirty())
        {
            e.Cancel = true;
        }
    }

    private bool ConfirmDiscardIfDirty()
    {
        if (!_viewModel.HasUnsavedChanges)
        {
            return true;
        }

        return _dialogService.Confirm(
            title: "Discard Unsaved Changes?",
            message: "You have unsaved customer changes. Close this dialog and discard your edits?",
            confirmText: "Discard Changes",
            cancelText: "Continue Editing",
            isDestructive: true);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.RequestClose -= OnRequestClose;
        Closing -= OnDialogClosing;
        base.OnClosed(e);
    }
}
