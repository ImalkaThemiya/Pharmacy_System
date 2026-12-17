using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.ViewModels.Purchasing;

/// <summary>
/// Read-only presentation row for supplier purchase history inside <see cref="SupplierDetailsViewModel"/>.
/// </summary>
public sealed record SupplierPurchaseHistoryRow(
    uint PurchaseId,
    string PurchaseNumber,
    string SupplierInvoiceNumberDisplay,
    string PurchaseDateDisplay,
    string StatusLabel,
    string StatusBadgeState,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    int LineCount,
    int TotalUnits,
    string RecordedByUsername);

/// <summary>
/// ViewModel backing the read-only Supplier Details and Purchase History modal dialog.
/// </summary>
public sealed class SupplierDetailsViewModel : BaseViewModel
{
    private readonly Func<uint, Task>? _onViewPurchaseDetails;
    private readonly AsyncRelayCommand _viewPurchaseDetailsCommand;

    public SupplierDetailsViewModel(
        SupplierDetailsDto details,
        IReadOnlyList<PurchaseListItem>? purchaseHistory = null,
        string? dateFormat = null,
        Func<uint, Task>? onViewPurchaseDetails = null)
    {
        ArgumentNullException.ThrowIfNull(details);

        _onViewPurchaseDetails = onViewPurchaseDetails;
        _viewPurchaseDetailsCommand = new AsyncRelayCommand(
            param => ExecuteViewPurchaseDetailsAsync(param as SupplierPurchaseHistoryRow),
            param => CanViewPurchaseDetails && !IsBusy && param is SupplierPurchaseHistoryRow);

        Supplier supplier = details.Supplier;
        SupplierPurchaseSummaryDto summary = details.PurchaseSummary;

        string activeDateFormat = SupportedDateFormats.IsSupported(dateFormat)
            ? dateFormat!.Trim()
            : SupportedDateFormats.IsoDate;
        string dateTimeFormat = $"{activeDateFormat} HH:mm";

        PageTitle = supplier.SupplierName;
        PageSubtitle = $"Supplier Code: {supplier.SupplierCode}";

        SupplierId = supplier.SupplierId;
        SupplierCode = supplier.SupplierCode;
        SupplierName = supplier.SupplierName;
        ContactPersonDisplay = string.IsNullOrWhiteSpace(supplier.ContactPerson) ? "—" : supplier.ContactPerson;
        Phone = supplier.Phone;
        EmailDisplay = string.IsNullOrWhiteSpace(supplier.Email) ? "—" : supplier.Email;
        AddressDisplay = string.IsNullOrWhiteSpace(supplier.Address) ? "—" : supplier.Address;

        IsActive = supplier.IsActive;
        StatusLabel = supplier.IsActive ? "Active" : "Inactive";
        StatusBadgeState = supplier.IsActive ? "Success" : "Neutral";

        CreatedAtDisplay = supplier.CreatedAt.ToString(dateTimeFormat, CultureInfo.InvariantCulture);
        UpdatedAtDisplay = supplier.UpdatedAt.ToString(dateTimeFormat, CultureInfo.InvariantCulture);

        TotalPurchaseCount = Math.Max(summary.TotalPurchaseCount, purchaseHistory?.Count ?? 0);
        ReceivedPurchaseCount = summary.ReceivedPurchaseCount;
        TotalExpenditureDisplay = $"LKR {summary.TotalExpenditureLkr:N2}";
        LastReceivedDateDisplay = summary.LastPurchaseDate.HasValue
            ? summary.LastPurchaseDate.Value.ToString(activeDateFormat, CultureInfo.InvariantCulture)
            : "None";

        PurchaseHistory = new ObservableCollection<SupplierPurchaseHistoryRow>(
            (purchaseHistory ?? Array.Empty<PurchaseListItem>())
                .Select(p => new SupplierPurchaseHistoryRow(
                    PurchaseId: p.PurchaseId,
                    PurchaseNumber: p.PurchaseNumber,
                    SupplierInvoiceNumberDisplay: string.IsNullOrWhiteSpace(p.SupplierInvoiceNumber) ? "—" : p.SupplierInvoiceNumber,
                    PurchaseDateDisplay: p.PurchaseDate.ToString(activeDateFormat, CultureInfo.InvariantCulture),
                    StatusLabel: p.Status.ToDisplayLabel(),
                    StatusBadgeState: p.Status switch
                    {
                        PurchaseStatus.Received => "Success",
                        PurchaseStatus.Pending => "Warning",
                        PurchaseStatus.Cancelled => "Error",
                        _ => "Neutral"
                    },
                    SubtotalAmountLkr: p.SubtotalAmountLkr,
                    DiscountAmountLkr: p.DiscountAmountLkr,
                    TotalAmountLkr: p.TotalAmountLkr,
                    LineCount: p.LineCount,
                    TotalUnits: p.TotalUnits,
                    RecordedByUsername: p.RecordedByUsername)));
    }

    public uint SupplierId { get; }

    public string SupplierCode { get; }

    public string SupplierName { get; }

    public string ContactPersonDisplay { get; }

    public string Phone { get; }

    public string EmailDisplay { get; }

    public string AddressDisplay { get; }

    public bool IsActive { get; }

    public string StatusLabel { get; }

    public string StatusBadgeState { get; }

    public string CreatedAtDisplay { get; }

    public string UpdatedAtDisplay { get; }

    public int TotalPurchaseCount { get; }

    public int ReceivedPurchaseCount { get; }

    public string TotalExpenditureDisplay { get; }

    public string LastReceivedDateDisplay { get; }

    public ObservableCollection<SupplierPurchaseHistoryRow> PurchaseHistory { get; }

    public bool HasPurchaseHistory => PurchaseHistory.Count > 0;

    public bool HasNoPurchaseHistory => PurchaseHistory.Count == 0;

    public bool CanViewPurchaseDetails => _onViewPurchaseDetails is not null;

    public ICommand ViewPurchaseDetailsCommand => _viewPurchaseDetailsCommand;

    public string PurchaseSummaryFooterNote =>
        "Summary metrics include RECEIVED purchases only. PENDING and CANCELLED purchases are excluded from received count and LKR expenditure.";

    private async Task ExecuteViewPurchaseDetailsAsync(SupplierPurchaseHistoryRow? row)
    {
        if (row is null || _onViewPurchaseDetails is null)
        {
            return;
        }

        IsBusy = true;
        _viewPurchaseDetailsCommand.RaiseCanExecuteChanged();
        try
        {
            await _onViewPurchaseDetails(row.PurchaseId);
        }
        finally
        {
            IsBusy = false;
            _viewPurchaseDetailsCommand.RaiseCanExecuteChanged();
        }
    }
}
