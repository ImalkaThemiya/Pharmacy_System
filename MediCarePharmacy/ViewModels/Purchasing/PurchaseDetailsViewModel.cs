using System.Collections.ObjectModel;
using System.Globalization;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Services.Purchasing;

namespace MediCarePharmacy.ViewModels.Purchasing;

/// <summary>
/// Read-only purchased line item row displayed inside <see cref="PurchaseDetailsViewModel"/>.
/// </summary>
public sealed record PurchaseDetailsLineRow(
    uint PurchaseItemId,
    uint MedicineId,
    string MedicineCode,
    string MedicineDisplayName,
    bool MedicineIsActive,
    string BatchNumber,
    string ManufactureDateDisplay,
    string ExpiryDateDisplay,
    int Quantity,
    decimal UnitPurchasePriceLkr,
    decimal UnitSellingPriceLkr,
    decimal LineTotalLkr,
    string UnitPurchasePriceDisplay,
    string UnitSellingPriceDisplay,
    string LineTotalDisplay,
    string BatchReferenceDisplay,
    string BatchStatusBadgeState);

/// <summary>
/// Read-only ViewModel backing <c>PurchaseDetailsDialog</c>.
/// Preserves historical purchase, supplier, medicine, and linked batch records even when
/// suppliers or medicines have subsequently been deactivated.
/// </summary>
public sealed class PurchaseDetailsViewModel : BaseViewModel
{
    public PurchaseDetailsViewModel(PurchaseDetailsDto details, string? dateFormat = null)
    {
        ArgumentNullException.ThrowIfNull(details);

        string activeDateFormat = SupportedDateFormats.IsSupported(dateFormat)
            ? dateFormat!.Trim()
            : SupportedDateFormats.IsoDate;
        string dateTimeFormat = $"{activeDateFormat} HH:mm";

        Details = details;
        PageTitle = details.PurchaseNumber;
        PageSubtitle = $"Supplier: {details.SupplierCode} · {details.SupplierName}";

        PurchaseId = details.PurchaseId;
        PurchaseNumber = details.PurchaseNumber;
        SupplierId = details.SupplierId;
        SupplierCode = details.SupplierCode;
        SupplierName = details.SupplierName;
        SupplierIsActive = details.SupplierIsActive;
        SupplierStatusLabel = details.SupplierIsActive ? "Active" : "Inactive";
        SupplierStatusBadgeState = details.SupplierIsActive ? "Success" : "Neutral";
        SupplierContactDisplay = string.IsNullOrWhiteSpace(details.SupplierContactPerson)
            ? "—"
            : details.SupplierContactPerson.Trim();
        SupplierPhoneDisplay = string.IsNullOrWhiteSpace(details.SupplierPhone)
            ? "—"
            : details.SupplierPhone.Trim();

        SupplierInvoiceNumberDisplay = string.IsNullOrWhiteSpace(details.SupplierInvoiceNumber)
            ? "—"
            : details.SupplierInvoiceNumber.Trim();
        PurchaseDateDisplay = details.PurchaseDate.ToString(activeDateFormat, CultureInfo.InvariantCulture);

        RecordedByDisplay = string.IsNullOrWhiteSpace(details.RecordedByFullName)
            ? details.RecordedByUsername
            : $"{details.RecordedByFullName} (@{details.RecordedByUsername})";

        Status = details.Status;
        StatusLabel = details.Status.ToDisplayLabel();
        StatusBadgeState = details.Status switch
        {
            PurchaseStatus.Received => "Success",
            PurchaseStatus.Pending => "Warning",
            PurchaseStatus.Cancelled => "Error",
            _ => "Neutral"
        };

        NotesDisplay = string.IsNullOrWhiteSpace(details.Notes) ? "No notes recorded." : details.Notes.Trim();
        HasNotes = !string.IsNullOrWhiteSpace(details.Notes);

        CreatedAtDisplay = details.CreatedAt.ToString(dateTimeFormat, CultureInfo.InvariantCulture);
        UpdatedAtDisplay = details.UpdatedAt.ToString(dateTimeFormat, CultureInfo.InvariantCulture);

        SubtotalAmountLkr = details.SubtotalAmountLkr;
        DiscountAmountLkr = details.DiscountAmountLkr;
        TotalAmountLkr = details.TotalAmountLkr;
        SubtotalDisplay = PurchaseCalculationService.FormatCurrency(details.SubtotalAmountLkr);
        DiscountDisplay = PurchaseCalculationService.FormatCurrency(details.DiscountAmountLkr);
        GrandTotalDisplay = PurchaseCalculationService.FormatCurrency(details.TotalAmountLkr);

        TotalLineItems = details.Items.Count;
        TotalUnits = details.Items.Sum(i => i.Quantity);

        Items = new ObservableCollection<PurchaseDetailsLineRow>(
            details.Items.Select(item =>
            {
                string medBaseName = string.IsNullOrWhiteSpace(item.DosageStrength)
                    ? $"{item.BrandName} ({item.GenericName})"
                    : $"{item.BrandName} ({item.GenericName} {item.DosageStrength})";
                string medDisplayName = item.MedicineIsActive
                    ? medBaseName
                    : $"{medBaseName} [Inactive]";

                string batchRef;
                string batchBadgeState;
                if (item.BatchId.HasValue && item.BatchId.Value > 0)
                {
                    string activeSuffix = item.BatchIsActive == false ? " · Inactive" : string.Empty;
                    string availPart = item.BatchAvailableQuantity.HasValue
                        ? $" (Avail: {item.BatchAvailableQuantity.Value})"
                        : string.Empty;
                    batchRef = $"Batch #{item.BatchId.Value}{availPart}{activeSuffix}";
                    batchBadgeState = item.BatchIsActive == false ? "Neutral" : "Success";
                }
                else
                {
                    batchRef = "Not Linked";
                    batchBadgeState = "Neutral";
                }

                return new PurchaseDetailsLineRow(
                    PurchaseItemId: item.PurchaseItemId,
                    MedicineId: item.MedicineId,
                    MedicineCode: item.MedicineCode,
                    MedicineDisplayName: medDisplayName,
                    MedicineIsActive: item.MedicineIsActive,
                    BatchNumber: item.BatchNumber,
                    ManufactureDateDisplay: item.ManufactureDate.HasValue
                        ? item.ManufactureDate.Value.ToString(activeDateFormat, CultureInfo.InvariantCulture)
                        : "—",
                    ExpiryDateDisplay: item.ExpiryDate.ToString(activeDateFormat, CultureInfo.InvariantCulture),
                    Quantity: item.Quantity,
                    UnitPurchasePriceLkr: item.UnitPurchasePriceLkr,
                    UnitSellingPriceLkr: item.UnitSellingPriceLkr,
                    LineTotalLkr: item.LineTotalLkr,
                    UnitPurchasePriceDisplay: PurchaseCalculationService.FormatCurrency(item.UnitPurchasePriceLkr),
                    UnitSellingPriceDisplay: PurchaseCalculationService.FormatCurrency(item.UnitSellingPriceLkr),
                    LineTotalDisplay: PurchaseCalculationService.FormatCurrency(item.LineTotalLkr),
                    BatchReferenceDisplay: batchRef,
                    BatchStatusBadgeState: batchBadgeState);
            }));
    }

    public PurchaseDetailsDto Details { get; }

    public uint PurchaseId { get; }
    public string PurchaseNumber { get; }
    public uint SupplierId { get; }
    public string SupplierCode { get; }
    public string SupplierName { get; }
    public bool SupplierIsActive { get; }
    public string SupplierStatusLabel { get; }
    public string SupplierStatusBadgeState { get; }
    public string SupplierContactDisplay { get; }
    public string SupplierPhoneDisplay { get; }
    public string SupplierInvoiceNumberDisplay { get; }
    public string PurchaseDateDisplay { get; }
    public string RecordedByDisplay { get; }
    public PurchaseStatus Status { get; }
    public string StatusLabel { get; }
    public string StatusBadgeState { get; }
    public string NotesDisplay { get; }
    public bool HasNotes { get; }
    public string CreatedAtDisplay { get; }
    public string UpdatedAtDisplay { get; }

    public decimal SubtotalAmountLkr { get; }
    public decimal DiscountAmountLkr { get; }
    public decimal TotalAmountLkr { get; }
    public string SubtotalDisplay { get; }
    public string DiscountDisplay { get; }
    public string GrandTotalDisplay { get; }
    public int TotalLineItems { get; }
    public int TotalUnits { get; }

    public ObservableCollection<PurchaseDetailsLineRow> Items { get; }
    public bool HasItems => Items.Count > 0;
    public bool HasNoItems => Items.Count == 0;
}
