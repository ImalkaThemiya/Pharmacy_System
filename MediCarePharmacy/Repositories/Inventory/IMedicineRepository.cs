using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// Data-access contract for the <c>medicines</c> catalog table.
/// </summary>
public interface IMedicineRepository
{
    Task<IReadOnlyList<MedicineLookupItem>> SearchAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        bool includeInactive = false,
        CancellationToken cancellationToken = default);

    Task<Medicine?> GetByIdAsync(uint medicineId, CancellationToken cancellationToken = default);

    Task<MedicineLookupItem?> GetLookupByIdAsync(uint medicineId, CancellationToken cancellationToken = default);

    Task<MedicineLookupItem?> GetLookupByBarcodeAsync(string barcode, CancellationToken cancellationToken = default);

    Task<MedicineLookupItem?> GetLookupByCodeAsync(string medicineCode, CancellationToken cancellationToken = default);

    Task<bool> ExistsByCodeAsync(string medicineCode, uint? excludeMedicineId = null, CancellationToken cancellationToken = default);

    Task<bool> ExistsByBarcodeAsync(string barcode, uint? excludeMedicineId = null, CancellationToken cancellationToken = default);

    Task<bool> ExistsByIdentityAsync(
        string genericName,
        string brandName,
        string dosageStrength,
        string dosageForm,
        string unitOfMeasure,
        uint? excludeMedicineId = null,
        CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(Medicine medicine, CancellationToken cancellationToken = default);

    Task UpdateAsync(Medicine medicine, CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(uint medicineId, bool isActive, CancellationToken cancellationToken = default);
}
