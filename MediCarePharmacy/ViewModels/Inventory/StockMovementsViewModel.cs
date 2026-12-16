namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Sub-ViewModel for browsing the append-only <c>stock_movements</c> audit ledger and reconciliation status.
/// </summary>
public sealed class StockMovementsViewModel : BaseViewModel
{
    public StockMovementsViewModel()
    {
        PageTitle = "Stock Movements";
        PageSubtitle = "Audit every stock-in, sale deduction, return, adjustment, and expiry write-off across all batches.";
    }
}
