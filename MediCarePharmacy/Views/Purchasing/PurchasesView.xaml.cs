using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Views.Purchasing;

/// <summary>
/// Interaction logic for PurchasesView.xaml.
/// Triggers initial Purchase History loading when loaded.
/// </summary>
public partial class PurchasesView : UserControl
{
    private bool _hasLoadedOnce;

    public PurchasesView()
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

        try
        {
            if (DataContext is PurchasesViewModel viewModel)
            {
                await viewModel.InitializeAsync();
            }
        }
        catch
        {
            // ViewModel handles and surfaces safe user-facing errors.
        }
    }
}
