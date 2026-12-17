using System.Windows;
using MediCarePharmacy.ViewModels.Admin;

namespace MediCarePharmacy.Views.Admin;

/// <summary>
/// Read-only modal window displaying non-sensitive user account details.
/// </summary>
public partial class UserDetailsWindow : Window
{
    public UserDetailsWindow(UserDetailsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
