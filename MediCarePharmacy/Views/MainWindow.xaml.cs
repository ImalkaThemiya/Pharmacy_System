using System.Windows;
using MediCarePharmacy.ViewModels;

namespace MediCarePharmacy.Views;

/// <summary>
/// Main desktop shell hosting sidebar navigation, header, and MVVM content region.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }
}
