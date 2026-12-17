using System.Windows;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.Views.Inventory.Dialogs;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// WPF implementation of <see cref="IMedicineDialogService"/>.
/// </summary>
public sealed class MedicineDialogService : IMedicineDialogService
{
    public bool ShowMedicineDialog(
        IMedicineService medicineService,
        IEnumerable<MedicineCategory> categories,
        MedicineFormMode mode,
        Medicine? existingMedicine = null,
        int sellableQuantity = 0)
    {
        MedicineFormViewModel viewModel = new(
            medicineService,
            categories,
            mode,
            existingMedicine,
            sellableQuantity);

        MedicineFormDialog dialog = new(viewModel);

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
