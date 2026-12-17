using System.Windows;
using System.Windows.Controls;
using MediCarePharmacy.ViewModels.Admin;

namespace MediCarePharmacy.Views.Admin;

/// <summary>
/// Interaction logic for UserProfileView.xaml.
/// </summary>
public partial class UserProfileView : UserControl
{
    private bool _hasLoadedOnce;

    public UserProfileView()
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

        if (DataContext is UserProfileViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
