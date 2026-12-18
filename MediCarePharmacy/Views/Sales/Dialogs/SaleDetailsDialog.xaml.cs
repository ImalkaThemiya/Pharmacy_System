using System.Windows;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Views.Sales.Dialogs;

public partial class SaleDetailsDialog : Window
{
    public SaleDetailsDialog(SaleDetailsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();
        DataContext = viewModel;

        // DataGridColumn is outside the WPF visual tree; set Admin-only margin column visibility explicitly.
        Visibility marginColumnVisibility = viewModel.CanViewFinancialMargins
            ? Visibility.Visible
            : Visibility.Collapsed;

        UnitCostColumn.Visibility = marginColumnVisibility;
        LineCogsColumn.Visibility = marginColumnVisibility;
        LineProfitColumn.Visibility = marginColumnVisibility;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
