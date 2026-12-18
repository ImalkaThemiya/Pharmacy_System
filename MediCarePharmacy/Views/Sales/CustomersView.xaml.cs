using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Views.Sales;

public partial class CustomersView : UserControl
{
    private bool _hasLoaded;

    public CustomersView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_hasLoaded)
        {
            return;
        }

        _hasLoaded = true;

        if (DataContext is CustomersViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
