namespace MediCarePharmacy.Models.Inventory;

/// <summary>
/// Shared read-only medicine lookup projection consumed by Member 2 (Inventory),
/// Member 3 (Purchases), and Member 4 (Sales/POS).
/// </summary>
public sealed record MedicineLookupItem(
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    uint CategoryId,
    string CategoryName,
    string DosageStrength,
    string DosageForm,
    string UnitOfMeasure,
    uint ReorderLevel,
    bool RequiresPrescription,
    string? Barcode,
    int SellableQuantity,
    bool IsActive);

/// <summary>
/// Read-only batch projection returned by FEFO queries and batch listings (prices in LKR).
/// </summary>
public sealed record BatchInventoryItem(
    uint BatchId,
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    uint SupplierId,
    string SupplierName,
    uint? PurchaseItemId,
    string BatchNumber,
    DateOnly? ManufactureDate,
    DateOnly ExpiryDate,
    int DaysUntilExpiry,
    decimal PurchasePrice,
    decimal SellingPrice,
    int ReceivedQuantity,
    int AvailableQuantity,
    bool IsActive);

/// <summary>
/// Represents a single FEFO batch allocation slice returned to Sales/POS so <c>sale_items</c>
/// can record exact batch references and historical LKR cost/selling price snapshots.
/// </summary>
public sealed record FefoBatchAllocation(
    uint BatchId,
    uint MedicineId,
    string BatchNumber,
    DateOnly ExpiryDate,
    int AllocatedQuantity,
    int AvailableBeforeAllocation,
    decimal UnitPurchasePrice,
    decimal UnitSellingPrice);

/// <summary>
/// Shared intake payload passed by Member 3 (Purchases) inside an active purchase transaction
/// to create a <c>medicine_batches</c> row and its matching <c>PURCHASE_IN</c> movement.
/// </summary>
public sealed record BatchIntakeRequest(
    uint MedicineId,
    uint SupplierId,
    uint? PurchaseItemId,
    uint? PurchaseId,
    string BatchNumber,
    DateOnly? ManufactureDate,
    DateOnly ExpiryDate,
    decimal PurchasePrice,
    decimal SellingPrice,
    int Quantity,
    uint? PerformedByUserId,
    string? Reason = null);

/// <summary>
/// Payload for manual stock adjustments (<c>ADJUSTMENT_IN</c> / <c>ADJUSTMENT_OUT</c>).
/// </summary>
public sealed record StockAdjustmentRequest(
    uint BatchId,
    StockMovementType MovementType,
    int Quantity,
    uint? PerformedByUserId,
    string Reason);

/// <summary>
/// Medicine-level sellable vs. expired stock summary projection.
/// </summary>
public sealed record InventorySummaryItem(
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string CategoryName,
    string DosageStrength,
    string DosageForm,
    string UnitOfMeasure,
    bool RequiresPrescription,
    uint ReorderLevel,
    int SellableQuantity,
    int ExpiredQuantity);

/// <summary>
/// Low-stock alert projection for active medicines whose sellable stock is at or below <see cref="ReorderLevel"/>.
/// </summary>
public sealed record LowStockAlertItem(
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string DosageStrength,
    uint ReorderLevel,
    int SellableQuantity,
    int ShortageBelowReorder);

/// <summary>
/// Expiry and near-expiry alert projection for active batches with positive remaining stock.
/// </summary>
public sealed record ExpiryAlertItem(
    uint BatchId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string SupplierName,
    string BatchNumber,
    DateOnly ExpiryDate,
    int DaysRemaining,
    int AvailableQuantity,
    decimal UnitCostLkr,
    decimal StockCostAtRiskLkr,
    string ExpiryStatus);

/// <summary>
/// Audit ledger row projection for displaying stock movement history.
/// </summary>
public sealed record StockMovementHistoryItem(
    ulong MovementId,
    uint BatchId,
    string MedicineCode,
    string MedicineName,
    string BatchNumber,
    StockMovementType MovementType,
    int QuantityChange,
    int QuantityBefore,
    int QuantityAfter,
    StockMovementReferenceType ReferenceType,
    uint? ReferenceId,
    string? PerformedByUsername,
    string? Reason,
    DateTime MovementDate);

/// <summary>
/// Reconciliation check comparing <c>medicine_batches.available_quantity</c> against
/// <c>SUM(stock_movements.quantity_change)</c>. Variance should always be zero.
/// </summary>
public sealed record StockReconciliationItem(
    uint BatchId,
    string MedicineCode,
    string BatchNumber,
    int BatchAvailableQuantity,
    int LedgerNetQuantity,
    int Variance);

/// <summary>
/// Category-level sellable inventory valuation report projection (LKR).
/// </summary>
public sealed record InventoryValuationItem(
    uint CategoryId,
    string CategoryName,
    int ActiveMedicines,
    int SellableBatches,
    int TotalUnits,
    decimal TotalCostValueLkr,
    decimal TotalRetailValueLkr,
    decimal PotentialGrossMarginLkr);

/// <summary>
/// Read-only category projection including assigned medicine counts for Category Management.
/// </summary>
public sealed record MedicineCategorySummaryItem(
    uint CategoryId,
    string CategoryName,
    string? Description,
    bool IsActive,
    int AssignedMedicineCount,
    int ActiveMedicineCount,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// Minimal read-only supplier reference for batch display/selection.
/// Full supplier management and entity models belong to Member 3 (Purchasing).
/// </summary>
public sealed record SupplierReferenceItem(
    uint SupplierId,
    string SupplierCode,
    string SupplierName);
