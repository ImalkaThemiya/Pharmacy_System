using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Services.Inventory.Contracts;

/// <summary>
/// Shared read-only medicine lookup contract owned by Member 02 (Inventory) and consumed by
/// Member 03 (Purchases) and Member 04 (Sales/POS).
/// </summary>
public interface IMedicineLookupService
{
    /// <summary>
    /// Searches active catalog medicines by code, generic name, brand name, or barcode,
    /// returning live non-expired sellable stock counts.
    /// </summary>
    Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        CancellationToken cancellationToken = default);

    Task<MedicineLookupItem?> GetByIdAsync(uint medicineId, CancellationToken cancellationToken = default);

    Task<MedicineLookupItem?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default);

    Task<MedicineLookupItem?> GetByCodeAsync(string medicineCode, CancellationToken cancellationToken = default);
}
