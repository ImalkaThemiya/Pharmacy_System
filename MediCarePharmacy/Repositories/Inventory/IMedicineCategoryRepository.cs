using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// Data-access contract for <c>medicine_categories</c>.
/// Master records are deactivated (<c>is_active = 0</c>) rather than deleted.
/// </summary>
public interface IMedicineCategoryRepository
{
    Task<IReadOnlyList<MedicineCategory>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<MedicineCategory?> GetByIdAsync(uint categoryId, CancellationToken cancellationToken = default);

    Task<bool> ExistsByNameAsync(string categoryName, uint? excludeCategoryId = null, CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(MedicineCategory category, CancellationToken cancellationToken = default);

    Task UpdateAsync(MedicineCategory category, CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(uint categoryId, bool isActive, CancellationToken cancellationToken = default);
}
