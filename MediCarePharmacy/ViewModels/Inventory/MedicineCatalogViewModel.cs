namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Sub-ViewModel for managing the master <c>medicines</c> catalog (search, create, edit, deactivate).
/// </summary>
public sealed class MedicineCatalogViewModel : BaseViewModel
{
    public MedicineCatalogViewModel()
    {
        PageTitle = "Medicine Catalog";
        PageSubtitle = "Manage generic/brand names, dosage strengths, forms, units, barcodes, prescription flags, and reorder levels.";
    }
}
