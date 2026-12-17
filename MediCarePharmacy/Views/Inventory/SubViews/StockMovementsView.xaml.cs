using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.SubViews;

public partial class StockMovementsView : UserControl
{
    public StockMovementsView()
    {
        InitializeComponent();
    }

    private async void StockMovementsView_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is StockMovementsViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
