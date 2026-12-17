using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.SubViews;

public partial class InventoryReportsView : UserControl
{
    public InventoryReportsView()
    {
        InitializeComponent();
    }

    private async void InventoryReportsView_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is InventoryReportsViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
