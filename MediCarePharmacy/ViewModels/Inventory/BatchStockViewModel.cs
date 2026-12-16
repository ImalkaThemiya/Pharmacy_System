namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Sub-ViewModel for batch-level stock management, FEFO ordering, batch pricing, and manual adjustments.
/// </summary>
public sealed class BatchStockViewModel : BaseViewModel
{
    public BatchStockViewModel()
    {
        PageTitle = "Batches & Stock Levels";
        PageSubtitle = "Inspect batch availability, FEFO priority, selling prices (LKR), and perform audited stock adjustments.";
    }
}
