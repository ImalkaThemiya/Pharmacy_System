using System.Windows;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Views.Auth;

namespace MediCarePharmacy;

/// <summary>
/// Application entry point enforcing startup initialization verification before allowing access.
/// </summary>
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {
            IAdministratorSetupService setupService = new AdministratorSetupService();
            SystemInitializationCheckResult initCheck = await setupService
                .CheckInitializationStatusAsync();

            switch (initCheck.Status)
            {
                case SystemInitializationStatus.SetupRequired:
                    RunFirstTimeSetupFlow();
                    break;

                case SystemInitializationStatus.AlreadyInitialized:
                    // TODO (Next Phase): Launch LoginWindow here instead of exiting.
                    MessageBox.Show(
                        "System initialization is already complete. First-time administrator setup was skipped.\n\n" +
                        "The Login screen will be integrated in the next phase. MediCarePharmacy will now exit safely without bypassing authentication.",
                        "MediCarePharmacy — Sign-In Pending",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    Shutdown(0);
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

    private void RunFirstTimeSetupFlow()
    {
        FirstTimeSetupWindow setupWindow = new();
        bool? dialogResult = setupWindow.ShowDialog();

        if (dialogResult == true && setupWindow.ViewModel.SetupCompleted)
        {
            // TODO (Next Phase): Transition directly to LoginWindow here.
            MessageBox.Show(
                $"{setupWindow.ViewModel.CompletionMessage}\n\n" +
                "The Login screen will be integrated in the next phase. MediCarePharmacy will now exit safely without granting unauthenticated access to the dashboard.",
                "MediCarePharmacy — Setup Complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        Shutdown(0);
    }
}
