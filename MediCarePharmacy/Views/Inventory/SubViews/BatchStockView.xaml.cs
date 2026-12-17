using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.SubViews;

public partial class BatchStockView : UserControl
{
    public BatchStockView()
    {
        InitializeComponent();
    }

    private async void BatchStockView_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is BatchStockViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
