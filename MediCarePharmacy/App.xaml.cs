using System.Windows;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Views;
using MediCarePharmacy.Views.Auth;

namespace MediCarePharmacy;

/// <summary>
/// Application entry point enforcing initialization checks, first-time setup,
/// and authenticated sign-in before opening the main workspace shell.
/// </summary>
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Keep explicit shutdown control across setup -> login -> main window transitions.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {
            IAdministratorSetupService setupService = new AdministratorSetupService();
            SystemInitializationCheckResult initCheck = await setupService
                .CheckInitializationStatusAsync();

            switch (initCheck.Status)
            {
                case SystemInitializationStatus.SetupRequired:
                    FirstTimeSetupWindow setupWindow = new();
                    bool? setupDialogResult = setupWindow.ShowDialog();
                    if (setupDialogResult != true || !setupWindow.ViewModel.SetupCompleted)
                    {
                        Shutdown(0);
                        return;
                    }

                    ShowLoginAndLaunchShell();
                    break;

                case SystemInitializationStatus.AlreadyInitialized:
                    ShowLoginAndLaunchShell();
                    break;

                case SystemInitializationStatus.DatabaseUnavailable:
                case SystemInitializationStatus.SchemaMissing:
                case SystemInitializationStatus.AdministratorRoleMissingOrInactive:
                default:
                    MessageBox.Show(
                        $"{initCheck.Message}\n\nPlease verify your MySQL Server, MEDICARE_DB_PASSWORD environment variable, and database schema scripts before restarting MediCarePharmacy.",
                        "MediCarePharmacy — Startup Initialization Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    Shutdown(1);
                    break;
            }
        }
        catch (Exception)
        {
            MessageBox.Show(
                "Unable to complete startup initialization checks. Please verify database configuration and retry.",
                "MediCarePharmacy — Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void ShowLoginAndLaunchShell()
    {
        LoginWindow loginWindow = new();
        bool? loginResult = loginWindow.ShowDialog();

        if (loginResult != true
            || !loginWindow.ViewModel.LoginSucceeded
            || !SessionService.Shared.HasValidSession())
        {
            SessionService.Shared.ClearSession();
            Shutdown(0);
            return;
        }

        MainWindow mainWindow = new();
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        mainWindow.Show();
    }
}
