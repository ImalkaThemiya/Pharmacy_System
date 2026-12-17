using System.Windows;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Views.Purchasing.Dialogs;

/// <summary>
/// Modal confirmation receipt displayed strictly after a committed purchase transaction.
/// </summary>
public partial class PurchaseReceiptDialog : Window
{
    public PurchaseReceiptDialog(PurchaseReceiptViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += (_, _) => Close();
    }
}
