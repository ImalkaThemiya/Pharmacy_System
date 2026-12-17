namespace MediCarePharmacy.Models.Purchasing;

/// <summary>
/// Domain entity mapped 1:1 to the <c>purchases</c> header table in <c>medicare_pharmacy</c>.
/// All monetary values are denominated in LKR (<c>DECIMAL(12,2)</c>).
/// </summary>
public sealed class Purchase
{
    public const int MaxPurchaseNumberLength = 40;
    public const int MaxSupplierInvoiceNumberLength = 60;
    public const int MaxNotesLength = 500;
    public const decimal MaxDecimalAmountLkr = 9_999_999_999.99m;

    public uint PurchaseId { get; set; }

    public string PurchaseNumber { get; set; } = string.Empty;

    public uint SupplierId { get; set; }

    public uint RecordedByUserId { get; set; }

    public string? SupplierInvoiceNumber { get; set; }

    public DateTime PurchaseDate { get; set; }

    public decimal SubtotalAmount { get; set; }

    public decimal DiscountAmount { get; set; }

    public decimal TotalAmount { get; set; }

    public PurchaseStatus Status { get; set; } = PurchaseStatus.Received;

    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
