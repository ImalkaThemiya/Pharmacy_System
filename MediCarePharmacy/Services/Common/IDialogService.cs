namespace MediCarePharmacy.Services.Common;

/// <summary>
/// Abstraction for displaying modal confirmation dialogs from MVVM ViewModels.
/// </summary>
public interface IDialogService
{
    bool Confirm(
        string title,
        string message,
        string confirmText = "Confirm",
        string cancelText = "Cancel",
        bool isDestructive = false);
}
