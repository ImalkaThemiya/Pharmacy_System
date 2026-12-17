using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Dialog abstraction for opening the Add, Edit, and View Category modal window from ViewModels.
/// </summary>
public interface ICategoryDialogService
{
    bool ShowCategoryDialog(
        IMedicineCategoryService categoryService,
        CategoryFormMode mode,
        MedicineCategory? existingCategory = null,
        int assignedMedicineCount = 0);
}
