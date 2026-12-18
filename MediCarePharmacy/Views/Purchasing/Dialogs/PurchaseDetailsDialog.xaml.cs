using System.Windows;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Views.Purchasing.Dialogs;

/// <summary>
/// Read-only modal dialog displaying full purchase header, supplier details, financial totals,
/// purchased medicine lines, and linked medicine batch references.
/// </summary>
public partial class PurchaseDetailsDialog : Window
{
    public PurchaseDetailsDialog(PurchaseDetailsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();
        DataContext = viewModel;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
