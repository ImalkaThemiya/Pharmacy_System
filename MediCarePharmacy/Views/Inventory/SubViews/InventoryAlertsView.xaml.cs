using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.SubViews;

public partial class InventoryAlertsView : UserControl
{
    public InventoryAlertsView()
    {
        InitializeComponent();
    }

    private async void InventoryAlertsView_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is InventoryAlertsViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
