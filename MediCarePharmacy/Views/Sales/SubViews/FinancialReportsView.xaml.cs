using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Views.Sales.SubViews;

/// <summary>
/// Interaction logic for FinancialReportsView.xaml.
/// Triggers initial financial report loading when first visible and detaches session listeners on unload.
/// </summary>
public partial class FinancialReportsView : UserControl
{
    private bool _hasLoadedOnce;

    public FinancialReportsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        IsVisibleChanged += OnIsVisibleChanged;
        Unloaded += OnUnloaded;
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

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is FinancialReportsViewModel viewModel)
        {
            viewModel.Detach();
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
            if (DataContext is FinancialReportsViewModel viewModel)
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
