using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Admin;

namespace MediCarePharmacy.Views.Admin;

/// <summary>
/// Interaction logic for UsersView.xaml.
/// Triggers initial user list loading once the view is loaded.
/// </summary>
public partial class UsersView : UserControl
{
    private bool _hasLoadedOnce;

    public UsersView()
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

        if (DataContext is UsersViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
