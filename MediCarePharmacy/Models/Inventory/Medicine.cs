namespace MediCarePharmacy.Models.Inventory;

/// <summary>
/// Domain entity mapped to the <c>medicines</c> master catalog table.
/// Stock quantities and pricing are tracked at batch level in <see cref="MedicineBatch"/>.
/// </summary>
public sealed class Medicine
{
    public uint MedicineId { get; set; }

    public string MedicineCode { get; set; } = string.Empty;

    public uint CategoryId { get; set; }

    public string GenericName { get; set; } = string.Empty;

    public string BrandName { get; set; } = string.Empty;

    public string DosageStrength { get; set; } = string.Empty;

    public string DosageForm { get; set; } = string.Empty;

    public string UnitOfMeasure { get; set; } = string.Empty;

    public uint ReorderLevel { get; set; } = 10;

    public bool RequiresPrescription { get; set; }

    public string? Barcode { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
