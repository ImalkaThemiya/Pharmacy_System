using System.ComponentModel;
using System.Windows;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.ViewModels;

namespace MediCarePharmacy.Views;

/// <summary>
/// Main desktop shell hosting sidebar navigation, header, and MVVM content region.
/// Enforces that an authenticated session exists at runtime.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        if (!DesignerProperties.GetIsInDesignMode(this) && !SessionService.Shared.HasValidSession())
        {
            throw new InvalidOperationException("MainWindow cannot be opened without an authenticated user session.");
        }

        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Detach();
        base.OnClosed(e);
    }
}
