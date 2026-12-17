using System.Windows;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Views.Components;

namespace MediCarePharmacy.Services.Common;

/// <summary>
/// WPF implementation of <see cref="IDialogService"/> using <see cref="ConfirmationDialog"/>.
/// </summary>
public sealed class DialogService : IDialogService
{
    public bool Confirm(
        string title,
        string message,
        string confirmText = "Confirm",
        string cancelText = "Cancel",
        bool isDestructive = false)
    {
        ConfirmationDialog dialog = new(title, message, confirmText, cancelText, isDestructive);
        AttachOwner(dialog);
        return dialog.ShowDialog() == true;
    }

    public void ShowAccessDenied(string? message = null)
    {
        string safeMessage = string.IsNullOrWhiteSpace(message)
            ? AuthorizationDeniedException.DefaultMessage
            : message;

        ConfirmationDialog dialog = new(
            title: "Access Denied",
            message: safeMessage,
            confirmText: "OK",
            cancelText: string.Empty,
            isDestructive: false);

        AttachOwner(dialog);
        dialog.ShowDialog();
    }

    private static void AttachOwner(Window dialog)
    {
        Window? owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsActive)
            ?? Application.Current?.MainWindow;

        if (owner is not null && owner != dialog)
        {
            dialog.Owner = owner;
        }
    }
}
