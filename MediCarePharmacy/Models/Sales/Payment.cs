namespace MediCarePharmacy.Models.Sales;

/// <summary>
/// Domain entity mapped 1:1 to the <c>payments</c> table in <c>medicare_pharmacy</c>.
/// Multiple payment rows may reference the same <c>sale_id</c> to support split settlements
/// where <c>SUM(amount_due) == sales.total_amount</c>.
/// </summary>
public sealed class Payment
{
    public const int MaxReferenceNumberLength = 80;

    public uint PaymentId { get; set; }

    public uint SaleId { get; set; }

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    /// <summary>Portion of invoice total settled by this payment row (LKR).</summary>
    public decimal AmountDue { get; set; }

    /// <summary>Tendered amount received for this payment row (LKR, must be &gt;= <see cref="AmountDue"/>).</summary>
    public decimal AmountPaid { get; set; }

    /// <summary>Change returned to customer (<c>AmountPaid - AmountDue</c>, must be <c>0.00</c> for non-cash).</summary>
    public decimal ChangeAmount { get; set; }

    /// <summary>
    /// Optional non-sensitive receipt or approval reference (max 80 chars).
    /// Must NEVER store card numbers (PAN), CVV codes, PINs, or sensitive payment credentials.
    /// </summary>
    public string? ReferenceNumber { get; set; }

    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Paid;

    public DateTime PaymentDate { get; set; }

    /// <summary>Authenticated operator who received the payment (<c>FK -> users.user_id</c>).</summary>
    public uint ReceivedByUserId { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
