namespace MediCarePharmacy.Models.Sales;

/// <summary>
/// Domain entity mapped 1:1 to the <c>sale_items</c> table in <c>medicare_pharmacy</c>.
/// Preserves historical <c>unit_purchase_price</c> and <c>unit_selling_price</c> (LKR) at the moment of sale.
/// Strictly follows 3NF: references <c>batch_id</c> directly without storing a redundant <c>medicine_id</c> column.
/// </summary>
public sealed class SaleItem
{
    public uint SaleItemId { get; set; }

    public uint SaleId { get; set; }

    /// <summary>
    /// Consumed batch identifier (<c>FK -> medicine_batches.batch_id</c>).
    /// Constrained unique per sale via <c>uq_sale_items_sale_batch (sale_id, batch_id)</c>.
    /// </summary>
    public uint BatchId { get; set; }

    public int Quantity { get; set; }

    /// <summary>Historical unit acquisition cost copied from <c>medicine_batches.purchase_price</c> (LKR).</summary>
    public decimal UnitPurchasePrice { get; set; }

    /// <summary>Historical unit selling price copied from <c>medicine_batches.selling_price</c> (LKR).</summary>
    public decimal UnitSellingPrice { get; set; }

    /// <summary>Line-level discount applied to this batch slice (LKR).</summary>
    public decimal DiscountAmount { get; set; }

    /// <summary>Net line total (<c>(Quantity * UnitSellingPrice) - DiscountAmount</c>, LKR).</summary>
    public decimal LineTotal { get; set; }

    public DateTime CreatedAt { get; set; }
}
