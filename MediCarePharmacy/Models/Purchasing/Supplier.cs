namespace MediCarePharmacy.Models.Purchasing;

/// <summary>
/// Domain entity mapped 1:1 to the <c>suppliers</c> table in <c>medicare_pharmacy</c>.
/// </summary>
public sealed class Supplier
{
    public const int MaxSupplierCodeLength = 30;
    public const int MaxSupplierNameLength = 150;
    public const int MaxContactPersonLength = 120;
    public const int MaxPhoneLength = 25;
    public const int MaxEmailLength = 150;
    public const int MaxAddressLength = 255;

    public uint SupplierId { get; set; }

    public string SupplierCode { get; set; } = string.Empty;

    public string SupplierName { get; set; } = string.Empty;

    public string? ContactPerson { get; set; }

    public string Phone { get; set; } = string.Empty;

    public string? Email { get; set; }

    public string? Address { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
