using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic service for managing <c>medicine_categories</c>.
/// Enforces validation, duplicate name prevention, RBAC authorization, soft deactivation,
/// and referential protection against deleting categories assigned to medicines.
/// </summary>
public sealed class MedicineCategoryService : IMedicineCategoryService
{
    public const int MaxCategoryNameLength = 100;
    public const int MaxDescriptionLength = 255;

    private readonly IMedicineCategoryRepository _categoryRepository;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;

    public MedicineCategoryService(
        IMedicineCategoryRepository categoryRepository,
        IInventoryAuthorizationProvider? authorizationProvider = null)
    {
        _categoryRepository = categoryRepository ?? throw new ArgumentNullException(nameof(categoryRepository));
        _authorizationProvider = authorizationProvider ?? new DefaultDenyInventoryAuthorizationProvider();
    }

    public async Task<IReadOnlyList<MedicineCategory>> GetAllAsync(
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _categoryRepository
                .GetAllAsync(includeInactive, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine categories");
        }
    }

    public async Task<IReadOnlyList<MedicineCategorySummaryItem>> SearchSummariesAsync(
        string? searchTerm = null,
        bool? isActiveFilter = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _categoryRepository
                .SearchSummariesAsync(searchTerm, isActiveFilter, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine categories");
        }
    }

    public async Task<MedicineCategory?> GetByIdAsync(uint categoryId, CancellationToken cancellationToken = default)
    {
        if (categoryId == 0)
        {
            return null;
        }

        try
        {
            return await _categoryRepository
                .GetByIdAsync(categoryId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine category");
        }
    }

    public async Task<uint> CreateAsync(MedicineCategory category, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();
        ArgumentNullException.ThrowIfNull(category);
        NormalizeCategory(category);
        ValidateCategory(category);

        try
        {
            if (await _categoryRepository.ExistsByNameAsync(category.CategoryName, null, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Category '{category.CategoryName}' already exists. Enter a unique category name.");
            }

            category.IsActive = true;
            return await _categoryRepository.CreateAsync(category, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine category");
        }
    }

    public async Task UpdateAsync(MedicineCategory category, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();
        ArgumentNullException.ThrowIfNull(category);

        if (category.CategoryId == 0)
        {
            throw new InvalidOperationException("A valid Category ID is required for updates.");
        }

        NormalizeCategory(category);
        ValidateCategory(category);

        try
        {
            MedicineCategory? existing = await _categoryRepository
                .GetByIdAsync(category.CategoryId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is null)
            {
                throw new InvalidOperationException($"Medicine category (ID {category.CategoryId}) was not found.");
            }

            if (await _categoryRepository.ExistsByNameAsync(category.CategoryName, category.CategoryId, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Category '{category.CategoryName}' already exists. Enter a unique category name.");
            }

            category.IsActive = existing.IsActive;
            await _categoryRepository.UpdateAsync(category, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine category");
        }
    }

    public async Task SetActiveStatusAsync(uint categoryId, bool isActive, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();

        if (categoryId == 0)
        {
            throw new InvalidOperationException("A valid Category ID is required.");
        }

        try
        {
            await _categoryRepository.SetActiveStatusAsync(categoryId, isActive, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine category");
        }
    }

    public async Task DeleteAsync(uint categoryId, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();

        if (categoryId == 0)
        {
            throw new InvalidOperationException("A valid Category ID is required.");
        }

        try
        {
            MedicineCategory? existing = await _categoryRepository
                .GetByIdAsync(categoryId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is null)
            {
                throw new InvalidOperationException($"Medicine category (ID {categoryId}) was not found.");
            }

            int assignedMedicines = await _categoryRepository
                .GetAssignedMedicineCountAsync(categoryId, cancellationToken)
                .ConfigureAwait(false);
            if (assignedMedicines > 0)
            {
                throw new InvalidOperationException(
                    $"Category '{existing.CategoryName}' cannot be deleted because it is currently assigned to " +
                    $"{assignedMedicines} medicine(s). Deactivate the category instead to preserve existing records.");
            }

            await _categoryRepository.DeleteAsync(categoryId, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine category");
        }
    }

    private void EnsureAuthorized()
    {
        if (!_authorizationProvider.CanManageCategories)
        {
            throw new UnauthorizedAccessException(_authorizationProvider.AccessDeniedMessage);
        }
    }

    private static void NormalizeCategory(MedicineCategory category)
    {
        category.CategoryName = category.CategoryName?.Trim() ?? string.Empty;
        category.Description = string.IsNullOrWhiteSpace(category.Description) ? null : category.Description.Trim();
    }

    private static void ValidateCategory(MedicineCategory category)
    {
        if (category.CategoryName.Length == 0)
        {
            throw new InvalidOperationException("Category Name is required.");
        }

        if (category.CategoryName.Length > MaxCategoryNameLength)
        {
            throw new InvalidOperationException($"Category Name cannot exceed {MaxCategoryNameLength} characters.");
        }

        if (category.Description is not null && category.Description.Length > MaxDescriptionLength)
        {
            throw new InvalidOperationException($"Description cannot exceed {MaxDescriptionLength} characters.");
        }
    }
}
