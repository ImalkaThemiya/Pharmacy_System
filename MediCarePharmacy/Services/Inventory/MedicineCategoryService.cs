using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic service for managing <c>medicine_categories</c>.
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

    public async Task<uint> CreateAsync(MedicineCategory category, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();
        ArgumentNullException.ThrowIfNull(category);
        ValidateCategory(category);

        try
        {
            if (await _categoryRepository.ExistsByNameAsync(category.CategoryName, null, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Category '{category.CategoryName.Trim()}' already exists.");
            }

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

        ValidateCategory(category);

        try
        {
            if (await _categoryRepository.ExistsByNameAsync(category.CategoryName, category.CategoryId, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Category '{category.CategoryName.Trim()}' already exists.");
            }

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

    private void EnsureAuthorized()
    {
        if (!_authorizationProvider.CanManageMedicines)
        {
            throw new UnauthorizedAccessException(_authorizationProvider.AccessDeniedMessage);
        }
    }

    private static void ValidateCategory(MedicineCategory category)
    {
        string name = category.CategoryName?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new InvalidOperationException("Category Name is required.");
        }

        if (name.Length > MaxCategoryNameLength)
        {
            throw new InvalidOperationException($"Category Name cannot exceed {MaxCategoryNameLength} characters.");
        }

        string? description = category.Description?.Trim();
        if (!string.IsNullOrEmpty(description) && description.Length > MaxDescriptionLength)
        {
            throw new InvalidOperationException($"Category Description cannot exceed {MaxDescriptionLength} characters.");
        }
    }
}
