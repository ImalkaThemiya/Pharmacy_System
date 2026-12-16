namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Sub-ViewModel for Member 02 inventory reports (summary, category valuation in LKR, and ledger reconciliation).
/// </summary>
public sealed class InventoryReportsViewModel : BaseViewModel
{
    public InventoryReportsViewModel()
    {
        PageTitle = "Inventory Reports";
        PageSubtitle = "Category inventory valuation (cost vs. retail in LKR), stock summaries, and ledger reconciliation.";
    }
}
