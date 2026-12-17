using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic service for Medicine Management (<see cref="IMedicineService"/>)
/// and shared read-only medicine lookup (<see cref="IMedicineLookupService"/>).
/// Enforces input validation, database uniqueness rules, soft deactivation, and RBAC write checks.
/// </summary>
public sealed class MedicineService : IMedicineService, IMedicineLookupService
{
    public const int MaxMedicineCodeLength = 30;
    public const int MaxGenericNameLength = 150;
    public const int MaxBrandNameLength = 150;
    public const int MaxDosageStrengthLength = 60;
    public const int MaxDosageFormLength = 60;
    public const int MaxUnitOfMeasureLength = 40;
    public const int MaxBarcodeLength = 64;
    public const uint MaxReorderLevel = 1_000_000;

    private readonly IMedicineRepository _medicineRepository;
    private readonly IMedicineCategoryRepository _categoryRepository;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;

    public MedicineService(
        IMedicineRepository medicineRepository,
        IMedicineCategoryRepository categoryRepository,
        IInventoryAuthorizationProvider? authorizationProvider = null)
    {
        _medicineRepository = medicineRepository ?? throw new ArgumentNullException(nameof(medicineRepository));
        _categoryRepository = categoryRepository ?? throw new ArgumentNullException(nameof(categoryRepository));
        _authorizationProvider = authorizationProvider ?? new DefaultDenyInventoryAuthorizationProvider();
    }

    public async Task<IReadOnlyList<MedicineLookupItem>> SearchAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        bool? isActiveFilter = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _medicineRepository
                .SearchAsync(searchTerm, categoryId, isActiveFilter, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicines");
        }
    }

    public Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        CancellationToken cancellationToken = default)
    {
        return SearchAsync(searchTerm, categoryId, isActiveFilter: true, cancellationToken);
    }

    public async Task<Medicine?> GetByIdAsync(uint medicineId, CancellationToken cancellationToken = default)
    {
        if (medicineId == 0)
        {
            return null;
        }

        try
        {
            return await _medicineRepository.GetByIdAsync(medicineId, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine");
        }
    }

    async Task<MedicineLookupItem?> IMedicineLookupService.GetByIdAsync(uint medicineId, CancellationToken cancellationToken)
    {
        if (medicineId == 0)
        {
            return null;
        }

        try
        {
            return await _medicineRepository.GetLookupByIdAsync(medicineId, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine");
        }
    }

    public async Task<MedicineLookupItem?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }

        try
        {
            return await _medicineRepository.GetLookupByBarcodeAsync(barcode, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine");
        }
    }

    public async Task<MedicineLookupItem?> GetByCodeAsync(string medicineCode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(medicineCode))
        {
            return null;
        }

        try
        {
            return await _medicineRepository.GetLookupByCodeAsync(medicineCode, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine");
        }
    }

    public async Task<uint> CreateAsync(Medicine medicine, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();
        ArgumentNullException.ThrowIfNull(medicine);

        NormalizeFields(medicine);
        ValidateMedicineFields(medicine);

        try
        {
            MedicineCategory? category = await _categoryRepository
                .GetByIdAsync(medicine.CategoryId, cancellationToken)
                .ConfigureAwait(false);
            if (category is null || !category.IsActive)
            {
                throw new InvalidOperationException("Select a valid, active medicine category.");
            }

            await ValidateUniquenessAsync(medicine, excludeMedicineId: null, cancellationToken).ConfigureAwait(false);

            medicine.IsActive = true;
            return await _medicineRepository.CreateAsync(medicine, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine");
        }
    }

    public async Task UpdateAsync(Medicine medicine, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();
        ArgumentNullException.ThrowIfNull(medicine);

        if (medicine.MedicineId == 0)
        {
            throw new InvalidOperationException("A valid Medicine ID is required for updates.");
        }

        NormalizeFields(medicine);
        ValidateMedicineFields(medicine);

        try
        {
            Medicine? existing = await _medicineRepository
                .GetByIdAsync(medicine.MedicineId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is null)
            {
                throw new InvalidOperationException($"Medicine (ID {medicine.MedicineId}) was not found.");
            }

            MedicineCategory? category = await _categoryRepository
                .GetByIdAsync(medicine.CategoryId, cancellationToken)
                .ConfigureAwait(false);
            if (category is null || (!category.IsActive && medicine.CategoryId != existing.CategoryId))
            {
                throw new InvalidOperationException("Select a valid, active medicine category.");
            }

            await ValidateUniquenessAsync(medicine, excludeMedicineId: medicine.MedicineId, cancellationToken).ConfigureAwait(false);
            await _medicineRepository.UpdateAsync(medicine, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine");
        }
    }

    public async Task SetActiveStatusAsync(uint medicineId, bool isActive, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();

        if (medicineId == 0)
        {
            throw new InvalidOperationException("A valid Medicine ID is required.");
        }

        try
        {
            await _medicineRepository.SetActiveStatusAsync(medicineId, isActive, cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine");
        }
    }

    private void EnsureAuthorized()
    {
        if (!_authorizationProvider.CanManageMedicines)
        {
            throw new UnauthorizedAccessException(_authorizationProvider.AccessDeniedMessage);
        }
    }

    private static void NormalizeFields(Medicine medicine)
    {
        medicine.MedicineCode = medicine.MedicineCode?.Trim() ?? string.Empty;
        medicine.GenericName = medicine.GenericName?.Trim() ?? string.Empty;
        medicine.BrandName = medicine.BrandName?.Trim() ?? string.Empty;
        medicine.DosageStrength = medicine.DosageStrength?.Trim() ?? string.Empty;
        medicine.DosageForm = medicine.DosageForm?.Trim() ?? string.Empty;
        medicine.UnitOfMeasure = medicine.UnitOfMeasure?.Trim() ?? string.Empty;
        medicine.Barcode = string.IsNullOrWhiteSpace(medicine.Barcode) ? null : medicine.Barcode.Trim();
    }

    private static void ValidateMedicineFields(Medicine medicine)
    {
        if (string.IsNullOrWhiteSpace(medicine.MedicineCode))
        {
            throw new InvalidOperationException("Medicine Code is required.");
        }

        if (medicine.MedicineCode.Length > MaxMedicineCodeLength)
        {
            throw new InvalidOperationException($"Medicine Code cannot exceed {MaxMedicineCodeLength} characters.");
        }

        if (medicine.CategoryId == 0)
        {
            throw new InvalidOperationException("Category is required.");
        }

        if (string.IsNullOrWhiteSpace(medicine.GenericName))
        {
            throw new InvalidOperationException("Generic Name is required.");
        }

        if (medicine.GenericName.Length > MaxGenericNameLength)
        {
            throw new InvalidOperationException($"Generic Name cannot exceed {MaxGenericNameLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(medicine.BrandName))
        {
            throw new InvalidOperationException("Brand Name is required.");
        }

        if (medicine.BrandName.Length > MaxBrandNameLength)
        {
            throw new InvalidOperationException($"Brand Name cannot exceed {MaxBrandNameLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(medicine.DosageStrength))
        {
            throw new InvalidOperationException("Dosage Strength is required.");
        }

        if (medicine.DosageStrength.Length > MaxDosageStrengthLength)
        {
            throw new InvalidOperationException($"Dosage Strength cannot exceed {MaxDosageStrengthLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(medicine.DosageForm))
        {
            throw new InvalidOperationException("Dosage Form is required.");
        }

        if (medicine.DosageForm.Length > MaxDosageFormLength)
        {
            throw new InvalidOperationException($"Dosage Form cannot exceed {MaxDosageFormLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(medicine.UnitOfMeasure))
        {
            throw new InvalidOperationException("Unit of Measure is required.");
        }

        if (medicine.UnitOfMeasure.Length > MaxUnitOfMeasureLength)
        {
            throw new InvalidOperationException($"Unit of Measure cannot exceed {MaxUnitOfMeasureLength} characters.");
        }

        if (medicine.ReorderLevel > MaxReorderLevel)
        {
            throw new InvalidOperationException($"Reorder Level cannot exceed {MaxReorderLevel:N0}.");
        }

        if (medicine.Barcode is not null && medicine.Barcode.Length > MaxBarcodeLength)
        {
            throw new InvalidOperationException($"Barcode cannot exceed {MaxBarcodeLength} characters.");
        }
    }

    private async Task ValidateUniquenessAsync(
        Medicine medicine,
        uint? excludeMedicineId,
        CancellationToken cancellationToken)
    {
        if (await _medicineRepository.ExistsByCodeAsync(medicine.MedicineCode, excludeMedicineId, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Medicine Code '{medicine.MedicineCode}' is already in use.");
        }

        if (!string.IsNullOrWhiteSpace(medicine.Barcode) &&
            await _medicineRepository.ExistsByBarcodeAsync(medicine.Barcode, excludeMedicineId, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Barcode '{medicine.Barcode}' is already assigned to another medicine.");
        }

        if (await _medicineRepository.ExistsByIdentityAsync(
                medicine.GenericName,
                medicine.BrandName,
                medicine.DosageStrength,
                medicine.DosageForm,
                medicine.UnitOfMeasure,
                excludeMedicineId,
                cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                "A medicine with the same Generic Name, Brand Name, Dosage Strength, Dosage Form, and Unit of Measure already exists.");
        }
    }
}
