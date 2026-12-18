using System.Windows;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.Views.Purchasing.Dialogs;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// WPF implementation of <see cref="IPurchaseDialogService"/> displaying <see cref="PurchaseReceiptDialog"/>.
/// </summary>
public sealed class PurchaseDialogService : IPurchaseDialogService
{
    public PurchaseReceiptAction ShowPurchaseReceiptDialog(PurchaseReceiptResult receipt, string dateFormat)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        PurchaseReceiptViewModel viewModel = new(receipt, dateFormat);
        PurchaseReceiptDialog dialog = new(viewModel);
        AttachOwner(dialog);
        dialog.ShowDialog();
        return viewModel.SelectedAction;
    }

    public void ShowPurchaseDetailsDialog(PurchaseDetailsDto details, string dateFormat)
    {
        ArgumentNullException.ThrowIfNull(details);

        PurchaseDetailsViewModel viewModel = new(details, dateFormat);
        PurchaseDetailsDialog dialog = new(viewModel);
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
