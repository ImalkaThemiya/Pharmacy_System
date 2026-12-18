namespace MediCarePharmacy.Models.Sales;

/// <summary>
/// Domain entity mapped 1:1 to the <c>customers</c> table in <c>medicare_pharmacy</c>.
/// Walk-in customers are represented by <c>sales.customer_id = NULL</c> rather than a synthetic row.
/// </summary>
public sealed class Customer
{
    public const int MaxFullNameLength = 120;
    public const int MaxPhoneLength = 25;
    public const int MaxEmailLength = 150;
    public const int MaxAddressLength = 255;

    public uint CustomerId { get; set; }

    public string FullName { get; set; } = string.Empty;

    /// <summary>
    /// Optional phone number. Enforced unique by <c>uq_customers_phone</c>;
    /// blank values must always be normalized to <c>null</c> before persistence.
    /// </summary>
    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Address { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public string StatusLabel => IsActive ? "Active" : "Inactive";

    /// <summary>
    /// Normalizes blank or whitespace-only optional fields to <c>null</c> so MySQL
    /// unique indexes (<c>uq_customers_phone</c>) never collide on empty strings.
    /// </summary>
    public static string? NormalizeOptionalText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
