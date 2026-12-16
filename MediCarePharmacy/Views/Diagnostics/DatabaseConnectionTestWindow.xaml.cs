using System.Windows;
using MediCarePharmacy.ViewModels.Diagnostics;

namespace MediCarePharmacy.Views.Diagnostics;

/// <summary>
/// Standalone development diagnostic window for testing local MySQL connectivity.
/// </summary>
public partial class DatabaseConnectionTestWindow : Window
{
    public DatabaseConnectionTestWindow()
    {
        InitializeComponent();
        DataContext = new DatabaseConnectionTestViewModel();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
