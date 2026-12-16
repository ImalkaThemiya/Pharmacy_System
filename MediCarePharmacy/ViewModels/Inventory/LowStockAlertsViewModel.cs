namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Sub-ViewModel for monitoring active medicines whose sellable (non-expired) stock is at or below reorder level.
/// </summary>
public sealed class LowStockAlertsViewModel : BaseViewModel
{
    public LowStockAlertsViewModel()
    {
        PageTitle = "Low-Stock Alerts";
        PageSubtitle = "Monitor active medicines whose non-expired sellable stock has reached or fallen below reorder thresholds.";
    }
}
