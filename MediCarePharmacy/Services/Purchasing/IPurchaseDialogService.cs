using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Post-receipt user navigation choice returned from the Purchase Receipt modal dialog.
/// </summary>
public enum PurchaseReceiptAction
{
    Close = 0,
    CreateAnotherPurchase = 1,
    ViewPurchaseDetails = 2
}

/// <summary>
/// Abstraction for displaying Member 03 purchase receipt and purchase details dialogs from MVVM ViewModels.
/// </summary>
public interface IPurchaseDialogService
{
    PurchaseReceiptAction ShowPurchaseReceiptDialog(PurchaseReceiptResult receipt, string dateFormat);

    void ShowPurchaseDetailsDialog(PurchaseDetailsDto details, string dateFormat);
}
