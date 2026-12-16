namespace MediCarePharmacy.Models.Inventory;

/// <summary>
/// Stock movement categories corresponding 1:1 with <c>stock_movements.movement_type</c>.
/// </summary>
public enum StockMovementType
{
    OpeningStock,
    PurchaseIn,
    SaleOut,
    ReturnIn,
    AdjustmentIn,
    AdjustmentOut,
    ExpiredWriteOff
}

/// <summary>
/// Reference source types corresponding 1:1 with <c>stock_movements.reference_type</c>.
/// </summary>
public enum StockMovementReferenceType
{
    Opening,
    Purchase,
    Sale,
    Adjustment,
    Expiry
}

/// <summary>
/// Conversion helpers between C# enums and exact MySQL <c>ENUM</c> literals.
/// </summary>
public static class StockMovementEnumMapper
{
    public static string ToDbValue(this StockMovementType movementType) => movementType switch
    {
        StockMovementType.OpeningStock => "OPENING_STOCK",
        StockMovementType.PurchaseIn => "PURCHASE_IN",
        StockMovementType.SaleOut => "SALE_OUT",
        StockMovementType.ReturnIn => "RETURN_IN",
        StockMovementType.AdjustmentIn => "ADJUSTMENT_IN",
        StockMovementType.AdjustmentOut => "ADJUSTMENT_OUT",
        StockMovementType.ExpiredWriteOff => "EXPIRED_WRITE_OFF",
        _ => throw new ArgumentOutOfRangeException(nameof(movementType), movementType, "Unsupported stock movement type.")
    };

    public static StockMovementType ParseMovementType(string dbValue) => dbValue switch
    {
        "OPENING_STOCK" => StockMovementType.OpeningStock,
        "PURCHASE_IN" => StockMovementType.PurchaseIn,
        "SALE_OUT" => StockMovementType.SaleOut,
        "RETURN_IN" => StockMovementType.ReturnIn,
        "ADJUSTMENT_IN" => StockMovementType.AdjustmentIn,
        "ADJUSTMENT_OUT" => StockMovementType.AdjustmentOut,
        "EXPIRED_WRITE_OFF" => StockMovementType.ExpiredWriteOff,
        _ => throw new ArgumentOutOfRangeException(nameof(dbValue), dbValue, "Unknown database stock movement type.")
    };

    public static string ToDbValue(this StockMovementReferenceType referenceType) => referenceType switch
    {
        StockMovementReferenceType.Opening => "OPENING",
        StockMovementReferenceType.Purchase => "PURCHASE",
        StockMovementReferenceType.Sale => "SALE",
        StockMovementReferenceType.Adjustment => "ADJUSTMENT",
        StockMovementReferenceType.Expiry => "EXPIRY",
        _ => throw new ArgumentOutOfRangeException(nameof(referenceType), referenceType, "Unsupported stock movement reference type.")
    };

    public static StockMovementReferenceType ParseReferenceType(string dbValue) => dbValue switch
    {
        "OPENING" => StockMovementReferenceType.Opening,
        "PURCHASE" => StockMovementReferenceType.Purchase,
        "SALE" => StockMovementReferenceType.Sale,
        "ADJUSTMENT" => StockMovementReferenceType.Adjustment,
        "EXPIRY" => StockMovementReferenceType.Expiry,
        _ => throw new ArgumentOutOfRangeException(nameof(dbValue), dbValue, "Unknown database reference type.")
    };

    public static bool IsInbound(this StockMovementType movementType) => movementType is
        StockMovementType.OpeningStock or
        StockMovementType.PurchaseIn or
        StockMovementType.ReturnIn or
        StockMovementType.AdjustmentIn;
}
