using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.SubViews;

public partial class CategoryManagementView : UserControl
{
    public CategoryManagementView()
    {
        InitializeComponent();
    }

    private async void CategoryManagementView_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is CategoryManagementViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
