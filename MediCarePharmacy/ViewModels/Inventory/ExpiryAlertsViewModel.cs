namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Sub-ViewModel for expired and near-expiry (30 / 60 / 90 day) batch alerts and expiry write-offs.
/// </summary>
public sealed class ExpiryAlertsViewModel : BaseViewModel
{
    public ExpiryAlertsViewModel()
    {
        PageTitle = "Expiry Alerts";
        PageSubtitle = "Track expired batches (ineligible for sale), near-expiry stock at risk (LKR), and execute expiry write-offs.";
    }
}
