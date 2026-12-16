using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.SubViews;

public partial class MedicineCatalogView : UserControl
{
    public MedicineCatalogView()
    {
        InitializeComponent();
    }

    private async void MedicineCatalogView_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MedicineCatalogViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
