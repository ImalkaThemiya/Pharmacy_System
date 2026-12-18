using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Views.Purchasing;

/// <summary>
/// Interaction logic for SuppliersView.xaml.
/// Triggers initial supplier directory loading when loaded.
/// </summary>
public partial class SuppliersView : UserControl
{
    private bool _hasLoadedOnce;

    public SuppliersView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_hasLoadedOnce)
        {
            return;
        }

        _hasLoadedOnce = true;

        if (DataContext is SuppliersViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
