using System.Windows;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.Dialogs;

/// <summary>
/// Modal dialog for inspecting batch traceability and editing permissible batch fields.
/// </summary>
public partial class BatchDetailsDialog : Window
{
    public BatchDetailsDialog(BatchDetailsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        viewModel.RequestClose += OnRequestClose;
    }

    private void OnRequestClose(object? sender, bool saved)
    {
        DialogResult = saved;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
