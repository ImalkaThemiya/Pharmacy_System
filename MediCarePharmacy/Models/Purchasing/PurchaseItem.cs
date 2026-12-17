namespace MediCarePharmacy.Models.Purchasing;

/// <summary>
/// Domain entity mapped 1:1 to the <c>purchase_items</c> table in <c>medicare_pharmacy</c>.
/// Preserves historical batch acquisition and selling prices in LKR (<c>DECIMAL(12,2)</c>).
/// </summary>
public sealed class PurchaseItem
{
    public const int MaxBatchNumberLength = 60;
    public const decimal MaxDecimalAmountLkr = 9_999_999_999.99m;

    public uint PurchaseItemId { get; set; }

    public uint PurchaseId { get; set; }

    public uint MedicineId { get; set; }

    public string BatchNumber { get; set; } = string.Empty;

    public DateOnly? ManufactureDate { get; set; }

    public DateOnly ExpiryDate { get; set; }

    /// <summary>
    /// Positive whole-unit quantity constrained to signed <see cref="int"/> range so it aligns
    /// with <c>medicine_batches</c> and <c>BatchIntakeRequest</c>.
    /// </summary>
    public int Quantity { get; set; }

    public decimal UnitPurchasePrice { get; set; }

    public decimal UnitSellingPrice { get; set; }

    public decimal LineTotal { get; set; }

    public DateTime CreatedAt { get; set; }
}
