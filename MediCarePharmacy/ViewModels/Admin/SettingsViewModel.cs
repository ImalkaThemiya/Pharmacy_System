using System.Windows;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Views.Diagnostics;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// Placeholder ViewModel for Member 1 — Application configuration and development diagnostics.
/// </summary>
public sealed class SettingsViewModel : BaseViewModel
{
    public SettingsViewModel()
    {
        PageTitle = "Settings";
        PageSubtitle = "System configuration, environment diagnostics, and administrative preferences";
        OpenDatabaseDiagnosticsCommand = new RelayCommand(OpenDatabaseDiagnostics);
    }

    public ICommand OpenDatabaseDiagnosticsCommand { get; }

    private static void OpenDatabaseDiagnostics()
    {
        DatabaseConnectionTestWindow diagnosticWindow = new();

        Window? owner = Application.Current?.MainWindow;
        if (owner is not null && owner != diagnosticWindow)
        {
            diagnosticWindow.Owner = owner;
        }

        diagnosticWindow.ShowDialog();
    }
}
