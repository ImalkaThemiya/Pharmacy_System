namespace MediCarePharmacy.Models.Sales;

/// <summary>
/// Domain entity mapped 1:1 to the <c>sales</c> invoice header table in <c>medicare_pharmacy</c>.
/// All monetary fields are stored in Sri Lankan Rupees (<c>LKR</c>, <c>DECIMAL(12,2)</c>).
/// </summary>
public sealed class Sale
{
    public const int MaxInvoiceNumberLength = 40;
    public const int MaxNotesLength = 500;
    public const decimal MaxDecimalAmountLkr = 9_999_999_999.99m;

    public uint SaleId { get; set; }

    public string InvoiceNumber { get; set; } = string.Empty;

    /// <summary>
    /// Authenticated operator who completed the sale (<c>FK -> users.user_id</c>).
    /// Must always be resolved from <c>IAuthorizationService</c>, never from UI inputs.
    /// </summary>
    public uint CashierUserId { get; set; }

    /// <summary>
    /// Optional registered customer (<c>FK -> customers.customer_id</c>).
    /// <c>null</c> represents a walk-in retail customer.
    /// </summary>
    public uint? CustomerId { get; set; }

    public DateTime SaleDate { get; set; }

    /// <summary>Sum of <c>sale_items.line_total</c> across all batch lines (LKR).</summary>
    public decimal SubtotalAmount { get; set; }

    /// <summary>Invoice-level discount applied on top of line totals (LKR, <c>0 &lt;= discount &lt;= subtotal</c>).</summary>
    public decimal DiscountAmount { get; set; }

    /// <summary>Final payable invoice total (<c>SubtotalAmount - DiscountAmount</c>, LKR).</summary>
    public decimal TotalAmount { get; set; }

    public SaleStatus Status { get; set; } = SaleStatus.Completed;

    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
