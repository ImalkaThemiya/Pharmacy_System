using System.ComponentModel;
using System.Windows;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Views.Purchasing.Dialogs;

/// <summary>
/// Modal dialog for adding and editing suppliers.
/// </summary>
public partial class SupplierFormDialog : Window
{
    private readonly SupplierFormViewModel _viewModel;
    private readonly IDialogService _dialogService;
    private bool _allowCloseWithoutPrompt;

    public SupplierFormDialog(SupplierFormViewModel viewModel, IDialogService? dialogService = null)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _dialogService = dialogService ?? new DialogService();

        DataContext = _viewModel;
        _viewModel.RequestClose += OnRequestClose;
        Closing += OnClosing;
    }

    private void OnRequestClose(object? sender, bool saved)
    {
        if (!saved && _viewModel.HasUnsavedChanges)
        {
            if (!ConfirmDiscardUnsavedChanges())
            {
                return;
            }
        }

        _allowCloseWithoutPrompt = true;
        DialogResult = saved;
        Close();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_viewModel.IsBusy)
        {
            e.Cancel = true;
            return;
        }

        if (_allowCloseWithoutPrompt || !_viewModel.HasUnsavedChanges)
        {
            return;
        }

        if (!ConfirmDiscardUnsavedChanges())
        {
            e.Cancel = true;
        }
    }

    private bool ConfirmDiscardUnsavedChanges()
    {
        return _dialogService.Confirm(
            title: "Discard Unsaved Changes?",
            message: "You have unsaved changes for this supplier. Discard them and close?",
            confirmText: "Discard",
            cancelText: "Keep Editing",
            isDestructive: true);
    }
}
