using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.SubViews;

public partial class InventoryOverviewView : UserControl
{
    public InventoryOverviewView()
    {
        InitializeComponent();
    }

    private async void InventoryOverviewView_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is InventoryOverviewViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
