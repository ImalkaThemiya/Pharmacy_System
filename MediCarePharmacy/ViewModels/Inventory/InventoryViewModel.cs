namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Placeholder ViewModel for Member 2 — Batch-level inventory, FEFO tracking, expiry alerts, and stock adjustments.
/// </summary>
public sealed class InventoryViewModel : BaseViewModel
{
    public InventoryViewModel()
    {
        PageTitle = "Inventory";
        PageSubtitle = "Batch stock quantities, FEFO ordering, expiry monitoring, and stock movements";
    }
}
