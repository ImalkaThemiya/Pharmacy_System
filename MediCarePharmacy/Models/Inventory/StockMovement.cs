namespace MediCarePharmacy.Models.Inventory;

/// <summary>
/// Append-only inventory audit entry mapped to the <c>stock_movements</c> table.
/// </summary>
public sealed class StockMovement
{
    public ulong MovementId { get; set; }

    public uint BatchId { get; set; }

    public StockMovementType MovementType { get; set; }

    public int QuantityChange { get; set; }

    public int QuantityBefore { get; set; }

    public int QuantityAfter { get; set; }

    public StockMovementReferenceType ReferenceType { get; set; }

    public uint? ReferenceId { get; set; }

    public uint? PerformedByUserId { get; set; }

    public string? Reason { get; set; }

    public DateTime MovementDate { get; set; }

    public DateTime CreatedAt { get; set; }
}
