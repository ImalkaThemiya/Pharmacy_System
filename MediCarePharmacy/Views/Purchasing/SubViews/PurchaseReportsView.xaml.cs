using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Views.Purchasing.SubViews;

/// <summary>
/// Interaction logic for PurchaseReportsView.xaml.
/// Triggers initial report loading when first loaded or shown.
/// </summary>
public partial class PurchaseReportsView : UserControl
{
    private bool _hasLoadedOnce;

    public PurchaseReportsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (IsVisible)
        {
            await EnsureInitializedAsync();
        }
    }

    private async void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            await EnsureInitializedAsync();
        }
    }

    private async Task EnsureInitializedAsync()
    {
        if (_hasLoadedOnce)
        {
            return;
        }

        _hasLoadedOnce = true;

        try
        {
            if (DataContext is PurchaseReportsViewModel viewModel)
            {
                await viewModel.InitializeAsync();
            }
        }
        catch
        {
            // ViewModel handles safe error reporting.
        }
    }
}
