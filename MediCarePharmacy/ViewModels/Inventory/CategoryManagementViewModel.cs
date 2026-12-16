namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Sub-ViewModel for managing <c>medicine_categories</c> (create, edit, soft deactivate).
/// </summary>
public sealed class CategoryManagementViewModel : BaseViewModel
{
    public CategoryManagementViewModel()
    {
        PageTitle = "Medicine Categories";
        PageSubtitle = "Organize therapeutic classifications for medicines and inventory valuation reports.";
    }
}
