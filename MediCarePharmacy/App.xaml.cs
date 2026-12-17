using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Views;
using MediCarePharmacy.Views.Auth;

namespace MediCarePharmacy;

/// <summary>
/// Application entry point enforcing initialization checks, local settings loading,
/// first-time setup, authenticated sign-in, inactivity timeout monitoring, and safe logout transitions.
/// </summary>
public partial class App : Application
{
    private MainWindow? _activeMainWindow;
    private SessionInactivityMonitor? _inactivityMonitor;
    private DispatcherTimer? _inactivityTimer;
    private SessionTimeoutWarningWindow? _activeWarningWindow;
    private bool _isInputHookAttached;
    private bool _isTransitioningShell;
    private DateTime _lastMouseMoveRecordedUtc = DateTime.MinValue;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Keep explicit shutdown control across setup -> login -> main window transitions.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        SessionService.Shared.SessionChanged += OnSessionChanged;

        try
        {
            await SettingsService.Shared.LoadAsync();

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
        StopInactivityMonitoring();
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
                StopInactivityMonitoring();
                ShutdownMode = ShutdownMode.OnExplicitShutdown;

                CloseProtectedShellAndChildWindows();

                SessionEndReason endReason = SessionService.Shared.LastEndReason;
                if (endReason == SessionEndReason.InactivityTimeout)
                {
                    MessageBox.Show(
                        "Your session expired due to inactivity. Please sign in again to continue.",
                        "MediCarePharmacy — Session Expired",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                else if (endReason is SessionEndReason.CredentialsChanged or SessionEndReason.AccountOrRoleInvalidated)
                {
                    MessageBox.Show(
                        "Your session has ended after a password or account status update. Please sign in again.",
                        "MediCarePharmacy — Sign-In Required",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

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
        StopInactivityMonitoring();

        LoginWindow loginWindow = new();
        bool? loginResult = loginWindow.ShowDialog();

        if (loginResult != true
            || !loginWindow.ViewModel.LoginSucceeded
            || !SessionService.Shared.HasValidSession())
        {
            SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            Shutdown(0);
            return;
        }

        // Always construct a fresh MainWindow & MainViewModel so no previous user's state remains.
        MainWindow mainWindow = new();
        mainWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeMainWindow, mainWindow))
            {
                _activeMainWindow = null;
                StopInactivityMonitoring();
            }
        };

        _activeMainWindow = mainWindow;
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        StartInactivityMonitoring();
        mainWindow.Show();
    }

    private void CloseProtectedShellAndChildWindows()
    {
        if (_activeWarningWindow is not null)
        {
            try
            {
                _activeWarningWindow.Close();
            }
            catch
            {
                // Ignore already-closing warning windows.
            }

            _activeWarningWindow = null;
        }

        MainWindow? mainWindow = _activeMainWindow;
        _activeMainWindow = null;
        if (ReferenceEquals(MainWindow, mainWindow))
        {
            MainWindow = null;
        }

        foreach (Window openWindow in Windows.OfType<Window>().ToList())
        {
            if (!ReferenceEquals(openWindow, mainWindow))
            {
                try
                {
                    openWindow.Close();
                }
                catch
                {
                    // Best-effort closure of open dialogs owned by the shell.
                }
            }
        }

        mainWindow?.Close();
    }

    private void StartInactivityMonitoring()
    {
        StopInactivityMonitoring();

        _inactivityMonitor = new SessionInactivityMonitor(
            SessionService.Shared,
            SettingsService.Shared,
            PendingOperationTracker.Shared,
            TimeSpan.FromSeconds(ApplicationSettings.DefaultInactivityWarningSeconds));

        _inactivityMonitor.InactivityWarningTriggered += OnInactivityWarningTriggered;
        _inactivityMonitor.InactivityWarningCleared += OnInactivityWarningCleared;

        if (!_isInputHookAttached)
        {
            InputManager.Current.PreProcessInput += OnPreProcessInput;
            _isInputHookAttached = true;
        }

        _inactivityTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _inactivityTimer.Tick += OnInactivityTimerTick;
        _inactivityTimer.Start();
    }

    private void StopInactivityMonitoring()
    {
        if (_inactivityTimer is not null)
        {
            _inactivityTimer.Stop();
            _inactivityTimer.Tick -= OnInactivityTimerTick;
            _inactivityTimer = null;
        }

        if (_isInputHookAttached)
        {
            InputManager.Current.PreProcessInput -= OnPreProcessInput;
            _isInputHookAttached = false;
        }

        if (_inactivityMonitor is not null)
        {
            _inactivityMonitor.InactivityWarningTriggered -= OnInactivityWarningTriggered;
            _inactivityMonitor.InactivityWarningCleared -= OnInactivityWarningCleared;
            _inactivityMonitor.Dispose();
            _inactivityMonitor = null;
        }
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (_inactivityMonitor is null || !SessionService.Shared.HasValidSession())
        {
            return;
        }

        InputEventArgs input = e.StagingItem.Input;
        if (input is KeyEventArgs || input is MouseButtonEventArgs || input is MouseWheelEventArgs)
        {
            _inactivityMonitor.RecordUserActivity();
            return;
        }

        if (input is MouseEventArgs)
        {
            DateTime now = DateTime.UtcNow;
            if (now - _lastMouseMoveRecordedUtc >= TimeSpan.FromSeconds(1))
            {
                _lastMouseMoveRecordedUtc = now;
                _inactivityMonitor.RecordUserActivity();
            }
        }
    }

    private void OnInactivityTimerTick(object? sender, EventArgs e)
    {
        _inactivityMonitor?.Evaluate();
    }

    private void OnInactivityWarningTriggered(object? sender, InactivityWarningEventArgs e)
    {
        if (_activeWarningWindow is not null || _activeMainWindow is null || _isTransitioningShell)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_activeWarningWindow is not null || _activeMainWindow is null || _isTransitioningShell || !SessionService.Shared.HasValidSession())
            {
                return;
            }

            SessionTimeoutWarningWindow warningWindow = new(e.RemainingTime);
            if (_activeMainWindow.IsVisible)
            {
                warningWindow.Owner = _activeMainWindow;
            }

            _activeWarningWindow = warningWindow;
            bool? result = warningWindow.ShowDialog();
            _activeWarningWindow = null;

            if (!SessionService.Shared.HasValidSession())
            {
                return;
            }

            if (result == true)
            {
                _inactivityMonitor?.RecordUserActivity();
            }
            else if (warningWindow.TimedOutWithoutResponse)
            {
                SessionService.Shared.ExpireSession();
            }
            else
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        });
    }

    private void OnInactivityWarningCleared(object? sender, EventArgs e)
    {
        if (_activeWarningWindow is null)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_activeWarningWindow is not null)
            {
                try
                {
                    _activeWarningWindow.DialogResult = true;
                    _activeWarningWindow.Close();
                }
                catch
                {
                    // Best-effort close if already closing.
                }
            }
        });
    }
}
