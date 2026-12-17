using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Admin;

namespace MediCarePharmacy.Views.Admin;

public partial class SettingsView : UserControl
{
    private bool _hasLoadedOnce;

    public SettingsView()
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

        if (DataContext is SettingsViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
