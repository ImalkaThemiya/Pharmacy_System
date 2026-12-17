using System.Windows;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Views.Purchasing.Dialogs;

/// <summary>
/// Read-only modal dialog displaying supplier profile details and purchase history.
/// </summary>
public partial class SupplierDetailsDialog : Window
{
    public SupplierDetailsDialog(SupplierDetailsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
