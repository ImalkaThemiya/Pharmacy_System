using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic contract for managing <c>medicine_categories</c>.
/// </summary>
public interface IMedicineCategoryService
{
    Task<IReadOnlyList<MedicineCategory>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(MedicineCategory category, CancellationToken cancellationToken = default);

    Task UpdateAsync(MedicineCategory category, CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(uint categoryId, bool isActive, CancellationToken cancellationToken = default);
}
