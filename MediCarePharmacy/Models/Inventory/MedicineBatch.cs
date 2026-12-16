namespace MediCarePharmacy.Models.Inventory;

/// <summary>
/// Domain entity mapped to the <c>medicine_batches</c> table.
/// <see cref="AvailableQuantity"/> is the single consistent source of truth for batch stock.
/// Monetary values are denominated in LKR.
/// </summary>
public sealed class MedicineBatch
{
    public uint BatchId { get; set; }

    public uint MedicineId { get; set; }

    public uint SupplierId { get; set; }

    public uint? PurchaseItemId { get; set; }

    public string BatchNumber { get; set; } = string.Empty;

    public DateOnly? ManufactureDate { get; set; }

    public DateOnly ExpiryDate { get; set; }

    public decimal PurchasePrice { get; set; }

    public decimal SellingPrice { get; set; }

    public int ReceivedQuantity { get; set; }

    public int AvailableQuantity { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>
    /// Evaluates whether this batch is eligible for sale as of the specified date
    /// (active, positive available quantity, and strictly unexpired).
    /// </summary>
    public bool IsEligibleForSale(DateOnly today) =>
        IsActive && AvailableQuantity > 0 && ExpiryDate > today;
}
