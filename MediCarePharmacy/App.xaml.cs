using System.Windows;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Views;
using MediCarePharmacy.Views.Auth;

namespace MediCarePharmacy;

/// <summary>
/// Application entry point enforcing initialization checks, first-time setup,
/// authenticated sign-in, and reauthentication when credentials/sessions are invalidated.
/// </summary>
public partial class App : Application
{
    private MainWindow? _activeMainWindow;
    private bool _isTransitioningShell;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Keep explicit shutdown control across setup -> login -> main window transitions.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        SessionService.Shared.SessionChanged += OnSessionChanged;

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

    protected override void OnExit(ExitEventArgs e)
    {
        SessionService.Shared.SessionChanged -= OnSessionChanged;
        base.OnExit(e);
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (_isTransitioningShell || _activeMainWindow is null || SessionService.Shared.HasValidSession())
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_isTransitioningShell || _activeMainWindow is null || SessionService.Shared.HasValidSession())
            {
                return;
            }

            _isTransitioningShell = true;
            try
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;

                MainWindow windowToClose = _activeMainWindow;
                _activeMainWindow = null;
                windowToClose.Close();

                MessageBox.Show(
                    "Your session has ended (for example, after a password or account status update). Please sign in again.",
                    "MediCarePharmacy — Sign-In Required",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                ShowLoginAndLaunchShell();
            }
            finally
            {
                _isTransitioningShell = false;
            }
        });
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
        mainWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeMainWindow, mainWindow))
            {
                _activeMainWindow = null;
            }
        };
        _activeMainWindow = mainWindow;
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        mainWindow.Show();
    }
}
