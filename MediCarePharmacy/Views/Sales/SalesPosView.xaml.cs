using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Views.Sales;

public partial class SalesPosView : UserControl
{
    private bool _hasLoaded;

    public SalesPosView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_hasLoaded)
        {
            return;
        }

        _hasLoaded = true;

        if (DataContext is SalesPosViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is SalesPosViewModel viewModel)
        {
            viewModel.Detach();
        }
    }
}
