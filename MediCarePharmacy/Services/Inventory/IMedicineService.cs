using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic contract for managing the <c>medicines</c> master catalog.
/// </summary>
public interface IMedicineService
{
    Task<IReadOnlyList<MedicineLookupItem>> SearchAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        bool includeInactive = false,
        CancellationToken cancellationToken = default);

    Task<Medicine?> GetByIdAsync(uint medicineId, CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(Medicine medicine, CancellationToken cancellationToken = default);

    Task UpdateAsync(Medicine medicine, CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(uint medicineId, bool isActive, CancellationToken cancellationToken = default);
}
