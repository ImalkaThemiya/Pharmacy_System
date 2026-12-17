namespace MediCarePharmacy.Models.Inventory;

/// <summary>
/// Domain entity mapped to the <c>medicine_categories</c> table.
/// </summary>
public sealed class MedicineCategory
{
    public uint CategoryId { get; set; }

    public string CategoryName { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
