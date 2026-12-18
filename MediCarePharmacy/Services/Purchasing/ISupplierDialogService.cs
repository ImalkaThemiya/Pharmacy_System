using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Dialog abstraction for opening Supplier Add/Edit and Supplier Details modal dialogs from ViewModels.
/// </summary>
public interface ISupplierDialogService
{
    bool ShowAddSupplierDialog(ISupplierService supplierService);

    bool ShowEditSupplierDialog(ISupplierService supplierService, Supplier existingSupplier);

    void ShowSupplierDetailsDialog(
        SupplierDetailsDto details,
        IReadOnlyList<PurchaseListItem> purchaseHistory,
        string dateFormat,
        Func<uint, Task>? onViewPurchaseDetails = null);
}
