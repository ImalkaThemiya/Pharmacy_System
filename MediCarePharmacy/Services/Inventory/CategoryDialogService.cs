using System.Windows;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.Views.Inventory.Dialogs;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// WPF implementation of <see cref="ICategoryDialogService"/>.
/// </summary>
public sealed class CategoryDialogService : ICategoryDialogService
{
    public bool ShowCategoryDialog(
        IMedicineCategoryService categoryService,
        CategoryFormMode mode,
        MedicineCategory? existingCategory = null,
        int assignedMedicineCount = 0)
    {
        CategoryFormViewModel viewModel = new(
            categoryService,
            mode,
            existingCategory,
            assignedMedicineCount);

        CategoryFormDialog dialog = new(viewModel);

        Window? owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsActive)
            ?? Application.Current?.MainWindow;

        if (owner is not null && owner != dialog)
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }
}
