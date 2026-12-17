using System.Windows;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.Dialogs;

/// <summary>
/// Modal dialog for executing authorized, audited stock adjustments.
/// </summary>
public partial class StockAdjustmentDialog : Window
{
    public StockAdjustmentDialog(StockAdjustmentViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        viewModel.RequestClose += OnRequestClose;
    }

    private void OnRequestClose(object? sender, bool applied)
    {
        DialogResult = applied;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
