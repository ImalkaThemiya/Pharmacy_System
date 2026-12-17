using System.Windows;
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

        Window? owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsActive)
            ?? Application.Current?.MainWindow;

        if (owner is not null && owner != dialog)
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }
}
