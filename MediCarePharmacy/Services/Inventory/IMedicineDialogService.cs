using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Dialog abstraction for opening the Add, Edit, and View Medicine modal window from ViewModels.
/// </summary>
public interface IMedicineDialogService
{
    bool ShowMedicineDialog(
        IMedicineService medicineService,
        IEnumerable<MedicineCategory> categories,
        MedicineFormMode mode,
        Medicine? existingMedicine = null,
        int sellableQuantity = 0);
}
