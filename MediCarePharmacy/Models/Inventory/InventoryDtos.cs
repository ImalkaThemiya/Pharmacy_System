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
/// Filter categories for the Medicine Batch Management screen.
/// </summary>
public enum BatchStatusFilter
{
    All,
    SellableOnly,
    ExpiringSoon30Days,
    Expired,
    OutOfStock,
    Inactive
}

/// <summary>
/// Read-only batch projection returned by FEFO queries and batch listings (prices in LKR).
/// </summary>
public sealed record BatchInventoryItem(
    uint BatchId,
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string DosageStrength,
    string UnitOfMeasure,
    bool MedicineIsActive,
    uint SupplierId,
    string SupplierName,
    uint? PurchaseItemId,
    string? PurchaseNumber,
    string BatchNumber,
    DateOnly? ManufactureDate,
    DateOnly ExpiryDate,
    int DaysUntilExpiry,
    decimal PurchasePrice,
    decimal SellingPrice,
    int ReceivedQuantity,
    int AvailableQuantity,
    bool IsActive)
{
    public string MedicineDisplayName => $"{MedicineCode} · {BrandName} ({GenericName} {DosageStrength})";

    public string SupplierAndReferenceDisplay => string.IsNullOrWhiteSpace(PurchaseNumber)
        ? $"{SupplierName} (Opening / Unlinked)"
        : $"{SupplierName} · {PurchaseNumber}";

    public string ManufactureDateDisplay => ManufactureDate.HasValue
        ? ManufactureDate.Value.ToString("yyyy-MM-dd")
        : "—";

    public string ExpiryDateDisplay => ExpiryDate.ToString("yyyy-MM-dd");

    /// <summary>
    /// Strict BusinessRules.md sellability check: active medicine, active batch, positive stock, unexpired.
    /// </summary>
    public bool IsSellable => MedicineIsActive && IsActive && AvailableQuantity > 0 && DaysUntilExpiry > 0;

    public bool IsExpired => DaysUntilExpiry <= 0;

    public bool IsExpiringSoon => IsSellable && DaysUntilExpiry <= 30;

    public string StatusLabel
    {
        get
        {
            if (!IsActive) return "Inactive";
            if (IsExpired) return "Expired";
            if (AvailableQuantity <= 0) return "Out of Stock";
            if (!MedicineIsActive) return "Med Inactive";
            if (DaysUntilExpiry <= 30) return "Expiring Soon";
            return "Sellable";
        }
    }

    public string StatusBadgeState
    {
        get
        {
            if (!IsActive || AvailableQuantity <= 0 || !MedicineIsActive) return "Neutral";
            if (IsExpired) return "Error";
            if (DaysUntilExpiry <= 30) return "Warning";
            return "Success";
        }
    }
}

/// <summary>
/// Detailed batch record for the Batch Details &amp; Edit modal dialog.
/// </summary>
public sealed record BatchDetailItem(
    BatchInventoryItem Batch,
    DateTime? PurchaseDate,
    bool HasSaleReferences,
    int StockMovementCount,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    /// <summary>
    /// Manufacture and expiry dates may only be corrected if the batch is not tied to a purchase record
    /// and has not been referenced by any historical sale.
    /// </summary>
    public bool CanEditDates => !Batch.PurchaseItemId.HasValue && !HasSaleReferences;
}

/// <summary>
/// Summary KPI counts for the Batch Management header cards.
/// </summary>
public sealed record BatchSummaryMetrics(
    int TotalBatches,
    int TotalUnitsOnHand,
    int SellableBatches,
    int SellableUnits,
    int ExpiringSoonBatches,
    int ExpiredBatches,
    int ExpiredUnitsRemaining);

/// <summary>
/// Payload for authorized editing of permissible batch fields.
/// Intentionally omits ReceivedQuantity, AvailableQuantity, PurchasePrice, MedicineId, SupplierId, and PurchaseItemId.
/// </summary>
public sealed record BatchEditRequest(
    uint BatchId,
    decimal SellingPriceLkr,
    bool IsActive,
    DateOnly? ManufactureDate,
    DateOnly ExpiryDate,
    bool UpdateDates);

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
/// Stock status filter for the Inventory Overview screen.
/// </summary>
public enum InventoryStockStatusFilter
{
    All,
    InStock,
    LowStock,
    OutOfStock
}

/// <summary>
/// Top-level KPI metrics derived dynamically from <c>medicines</c> and <c>medicine_batches</c>.
/// </summary>
public sealed record InventoryOverviewMetrics(
    int TotalActiveMedicines,
    int TotalPhysicalUnits,
    int TotalSellableUnits,
    int TotalExpiredUnits,
    int TotalInactiveBatchUnits,
    int LowStockMedicineCount,
    int OutOfStockMedicineCount);

/// <summary>
/// Medicine-level aggregate inventory row distinguishing total physical stock from sellable stock.
/// All quantities are derived dynamically from <c>medicine_batches</c>; no duplicated totals are stored.
/// </summary>
public sealed record InventoryOverviewItem(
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
    int TotalBatchCount,
    int SellableBatchCount,
    int TotalPhysicalQuantity,
    int SellableQuantity,
    int ExpiredQuantity,
    int InactiveBatchQuantity)
{
    public string MedicineDisplayName => $"{BrandName} ({GenericName} {DosageStrength})";

    public int NonSellableQuantity => Math.Max(0, TotalPhysicalQuantity - SellableQuantity);

    public bool IsOutOfStock => SellableQuantity <= 0;

    public bool IsLowStock => SellableQuantity > 0 && SellableQuantity <= ReorderLevel;

    public string StockStatusLabel => IsOutOfStock
        ? "Out of Stock"
        : IsLowStock
            ? "Low Stock"
            : "In Stock";

    public string StockStatusBadgeState => IsOutOfStock
        ? "Error"
        : IsLowStock
            ? "Warning"
            : "Success";
}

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
/// Filter options for distinguishing expired batches with remaining stock vs. already disposed.
/// </summary>
public enum ExpiredBatchFilter
{
    All,
    WithRemainingStock,
    DisposedOnly
}

/// <summary>
/// Operational inventory dashboard snapshot derived live from <c>medicines</c> and <c>medicine_batches</c>.
/// Contains strictly non-financial inventory metrics (no acquisition costs, sales revenue, or profit).
/// </summary>
public sealed record DashboardInventorySnapshot(
    int TotalActiveMedicines,
    int TotalPhysicalUnits,
    int TotalSellableUnits,
    int ActiveBatchCount,
    int SellableBatchCount,
    int ExpiredBatchesWithStockCount,
    int ExpiringSoonBatchesCount,
    int LowStockMedicinesCount,
    int OutOfStockMedicinesCount);

/// <summary>
/// Read-only operational projection of a recently received medicine batch for the Inventory Manager dashboard.
/// Excludes acquisition costs and sales profit margins.
/// </summary>
public sealed record DashboardRecentBatchItem(
    uint BatchId,
    string BatchNumber,
    string MedicineCode,
    string BrandName,
    string GenericName,
    string DosageStrength,
    string SupplierName,
    int ReceivedQuantity,
    int AvailableQuantity,
    DateOnly ExpiryDate,
    DateTime CreatedAt,
    bool IsActive)
{
    public string MedicineDisplayName => $"{BrandName} ({GenericName} {DosageStrength})";
    public string ExpiryDateDisplay => ExpiryDate.ToString("yyyy-MM-dd");
    public string QuantityDisplay => $"{AvailableQuantity:N0} / {ReceivedQuantity:N0}";
    public bool IsExpired => ExpiryDate <= DateOnly.FromDateTime(DateTime.Today);
    public string StatusLabel => !IsActive
        ? "Inactive"
        : IsExpired
            ? "Expired"
            : AvailableQuantity <= 0
                ? "Depleted"
                : "Active";
    public string StatusBadgeState => !IsActive || AvailableQuantity <= 0
        ? "Neutral"
        : IsExpired
            ? "Error"
            : "Success";
}

/// <summary>
/// Reusable dashboard &amp; alerts KPI summary derived live from MySQL.
/// </summary>
public sealed record InventoryAlertSummary(
    int TotalActiveMedicines,
    int ExpiredBatchesWithStockCount,
    int ExpiredUnitsRemaining,
    decimal ExpiredCostAtRiskLkr,
    int ExpiredBatchesDisposedCount,
    int ExpiringWithinDays,
    int ExpiringSoonBatchesCount,
    int ExpiringSoonUnits,
    decimal ExpiringSoonCostAtRiskLkr,
    int LowStockMedicinesCount,
    int OutOfStockMedicinesCount)
{
    public int TotalExpiredBatchesCount => ExpiredBatchesWithStockCount + ExpiredBatchesDisposedCount;

    public int TotalReorderAlertCount => LowStockMedicinesCount + OutOfStockMedicinesCount;
}

/// <summary>
/// Detailed alert projection for Expired Batches and Batches Expiring Soon.
/// </summary>
public sealed record BatchExpiryAlertItem(
    uint BatchId,
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string DosageStrength,
    string SupplierName,
    string BatchNumber,
    DateOnly ExpiryDate,
    int DaysRemaining,
    int ReceivedQuantity,
    int AvailableQuantity,
    decimal UnitCostLkr,
    decimal StockCostAtRiskLkr,
    bool IsActive)
{
    public string MedicineDisplayName => $"{MedicineCode} · {BrandName} ({GenericName} {DosageStrength})";

    public string ExpiryDateDisplay => ExpiryDate.ToString("yyyy-MM-dd");

    public bool IsExpired => DaysRemaining <= 0;

    public bool IsDisposed => IsExpired && AvailableQuantity <= 0;

    public bool CanDispose => IsExpired && AvailableQuantity > 0;

    public string RemainingDaysDisplay => DaysRemaining switch
    {
        < 0 => $"{Math.Abs(DaysRemaining)}d overdue",
        0 => "Expires today",
        _ => $"{DaysRemaining}d left"
    };

    public string StatusLabel
    {
        get
        {
            if (IsDisposed) return "Expired · Disposed";
            if (IsExpired) return "Expired · Stock Left";
            return "Expiring Soon";
        }
    }

    public string StatusBadgeState
    {
        get
        {
            if (IsDisposed) return "Neutral";
            if (IsExpired) return "Error";
            return "Warning";
        }
    }
}

/// <summary>
/// Alert projection for Low-Stock and Out-of-Stock active medicines based on aggregate sellable stock.
/// </summary>
public sealed record StockLevelAlertItem(
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    uint CategoryId,
    string CategoryName,
    string DosageStrength,
    string UnitOfMeasure,
    uint ReorderLevel,
    int SellableQuantity,
    int TotalPhysicalQuantity,
    int ExpiredQuantity,
    int InactiveBatchQuantity,
    int ShortageBelowReorder)
{
    public string MedicineDisplayName => $"{BrandName} ({GenericName} {DosageStrength})";

    public bool IsOutOfStock => SellableQuantity <= 0;

    public int NonSellableQuantity => Math.Max(0, TotalPhysicalQuantity - SellableQuantity);

    public string StatusLabel => IsOutOfStock ? "Out of Stock" : "Low Stock";

    public string StatusBadgeState => IsOutOfStock ? "Error" : "Warning";
}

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
/// Audit ledger row projection for displaying read-only stock movement history.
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
    DateTime MovementDate)
{
    public string MovementDateDisplay => MovementDate.ToString("yyyy-MM-dd HH:mm:ss");

    public string MedicineDisplayName => $"{MedicineCode} · {MedicineName}";

    public string MovementTypeLabel => MovementType switch
    {
        StockMovementType.OpeningStock => "Opening Stock",
        StockMovementType.PurchaseIn => "Purchase In",
        StockMovementType.SaleOut => "Sale Out",
        StockMovementType.ReturnIn => "Return In",
        StockMovementType.AdjustmentIn => "Adjustment In",
        StockMovementType.AdjustmentOut => "Adjustment Out",
        StockMovementType.ExpiredWriteOff => "Expired Write-Off",
        _ => MovementType.ToDbValue()
    };

    public string MovementBadgeState => MovementType switch
    {
        StockMovementType.PurchaseIn or StockMovementType.ReturnIn or StockMovementType.AdjustmentIn => "Success",
        StockMovementType.SaleOut or StockMovementType.AdjustmentOut => "Warning",
        StockMovementType.ExpiredWriteOff => "Error",
        _ => "Neutral"
    };

    public string QuantityChangeDisplay => QuantityChange > 0
        ? $"+{QuantityChange}"
        : QuantityChange.ToString();

    public string ReferenceAndReasonDisplay
    {
        get
        {
            string refTag = ReferenceId.HasValue
                ? $"[{ReferenceType.ToDbValue()} #{ReferenceId.Value}]"
                : $"[{ReferenceType.ToDbValue()}]";

            return string.IsNullOrWhiteSpace(Reason)
                ? refTag
                : $"{refTag} {Reason}";
        }
    }

    public string ResponsibleUserDisplay => string.IsNullOrWhiteSpace(PerformedByUsername)
        ? "System / Unassigned"
        : PerformedByUsername;
}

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
    int Variance)
{
    public bool IsReconciled => Variance == 0;

    public string StatusLabel => IsReconciled ? "Reconciled" : "Discrepancy";

    public string StatusBadgeState => IsReconciled ? "Success" : "Error";
}

/// <summary>
/// Category-level inventory valuation report projection (LKR).
/// Explicitly separates physical acquisition cost (all batches) from sellable valuation
/// (strictly active medicines, active batches, unexpired) to prevent misleading calculations on expired/inactive stock.
/// </summary>
public sealed record InventoryValuationItem(
    uint CategoryId,
    string CategoryName,
    int ActiveMedicines,
    int SellableBatches,
    int PhysicalUnits,
    decimal PhysicalAcquisitionCostLkr,
    int SellableUnits,
    decimal SellableAcquisitionCostLkr,
    int NonSellableUnits,
    decimal NonSellableAcquisitionCostLkr,
    decimal SellableRetailValueLkr,
    decimal PotentialSellableMarginLkr);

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
