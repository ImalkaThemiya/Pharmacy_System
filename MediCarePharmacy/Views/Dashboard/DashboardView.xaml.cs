using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Dashboard;

namespace MediCarePharmacy.Views.Dashboard;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (DataContext is DashboardViewModel viewModel)
            {
                await viewModel.InitializeAsync();
            }
        }
        catch
        {
            // ViewModel handles safe error reporting without crashing the shell.
        }
    }
}
