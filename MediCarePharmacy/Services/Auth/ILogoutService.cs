using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Navigation;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Coordinates a safe, confirmed logout workflow that checks unsaved changes,
/// respects pending operations, clears session and navigation state, and returns to Login.
/// </summary>
public interface ILogoutService
{
    Task<bool> LogoutAsync(
        INavigationService? navigationService,
        Func<Task>? prepareForTransitionAsync = null);
}

/// <summary>
/// Default implementation of <see cref="ILogoutService"/>.
/// </summary>
public sealed class LogoutService : ILogoutService
{
    private readonly ISessionService _sessionService;
    private readonly IDialogService _dialogService;
    private readonly IPendingOperationTracker _pendingOperationTracker;

    public LogoutService()
        : this(SessionService.Shared, new DialogService(), PendingOperationTracker.Shared)
    {
    }

    public LogoutService(
        ISessionService sessionService,
        IDialogService dialogService,
        IPendingOperationTracker pendingOperationTracker)
    {
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _pendingOperationTracker = pendingOperationTracker ?? throw new ArgumentNullException(nameof(pendingOperationTracker));
    }

    public async Task<bool> LogoutAsync(
        INavigationService? navigationService,
        Func<Task>? prepareForTransitionAsync = null)
    {
        if (!_sessionService.HasValidSession())
        {
            navigationService?.ClearCurrentView();
            return true;
        }

        if (_pendingOperationTracker.HasActiveOperations)
        {
            bool waitConfirmed = _dialogService.Confirm(
                title: "Operation In Progress",
                message: "A database or business operation is currently in progress. Wait briefly for it to complete before signing out, or cancel logout to continue working?",
                confirmText: "Wait & Sign Out",
                cancelText: "Stay Signed In",
                isDestructive: false);

            if (!waitConfirmed)
            {
                return false;
            }

            await WaitForPendingOperationsAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            if (_pendingOperationTracker.HasActiveOperations)
            {
                _dialogService.Confirm(
                    title: "Operation Still Running",
                    message: "An operation is still completing. Please wait for it to finish before signing out so data is not lost.",
                    confirmText: "OK",
                    cancelText: string.Empty,
                    isDestructive: false);
                return false;
            }
        }

        IUnsavedChangesAware? unsavedAware = navigationService?.CurrentViewModel as IUnsavedChangesAware;
        bool hasUnsaved = unsavedAware?.HasUnsavedChanges ?? false;

        string promptMessage = hasUnsaved
            ? $"You have unsaved changes{(string.IsNullOrWhiteSpace(unsavedAware?.UnsavedChangesDescription) ? "" : $" ({unsavedAware!.UnsavedChangesDescription})")}. Signing out will discard unsaved edits and return to the sign-in screen."
            : $"Are you sure you want to sign out of MediCarePharmacy ({_sessionService.FullName} — {_sessionService.RoleName})?";

        bool confirmed = _dialogService.Confirm(
            title: hasUnsaved ? "Discard Unsaved Changes & Sign Out" : "Confirm Sign Out",
            message: promptMessage,
            confirmText: "Sign Out",
            cancelText: "Cancel",
            isDestructive: hasUnsaved);

        if (!confirmed)
        {
            return false;
        }

        if (hasUnsaved)
        {
            unsavedAware?.DiscardUnsavedChanges();
        }

        if (prepareForTransitionAsync is not null)
        {
            await prepareForTransitionAsync().ConfigureAwait(true);
        }

        navigationService?.ClearCurrentView();
        _sessionService.ClearSession(SessionEndReason.UserLogout);
        return true;
    }

    private async Task WaitForPendingOperationsAsync(TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (_pendingOperationTracker.HasActiveOperations && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50).ConfigureAwait(true);
        }
    }
}
