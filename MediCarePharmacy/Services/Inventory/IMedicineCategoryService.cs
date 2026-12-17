using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic contract for managing <c>medicine_categories</c>.
/// </summary>
public interface IMedicineCategoryService
{
    Task<IReadOnlyList<MedicineCategory>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MedicineCategorySummaryItem>> SearchSummariesAsync(
        string? searchTerm = null,
        bool? isActiveFilter = true,
        CancellationToken cancellationToken = default);

    Task<MedicineCategory?> GetByIdAsync(uint categoryId, CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(MedicineCategory category, CancellationToken cancellationToken = default);

    Task UpdateAsync(MedicineCategory category, CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(uint categoryId, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an unreferenced category. Always rejects categories referenced by medicines
    /// so historical and catalog referential integrity is preserved.
    /// </summary>
    Task DeleteAsync(uint categoryId, CancellationToken cancellationToken = default);
}
