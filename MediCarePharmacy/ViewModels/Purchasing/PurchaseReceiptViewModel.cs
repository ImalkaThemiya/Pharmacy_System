using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Services.Purchasing;

namespace MediCarePharmacy.ViewModels.Purchasing;

/// <summary>
/// ViewModel for the Purchase Received Successfully confirmation receipt dialog.
/// Displays authoritative committed purchase data returned by <see cref="IPurchaseService"/>.
/// </summary>
public sealed class PurchaseReceiptViewModel : ObservableObject
{
    public const string DialogTitle = "Purchase Received Successfully";
    public const string ConfirmationMessage =
        "The purchase has been recorded and the medicine batches have been added to inventory.";

    private readonly string _dateFormat;

    public PurchaseReceiptViewModel(PurchaseReceiptResult receipt, string? dateFormat = null)
    {
        Receipt = receipt ?? throw new ArgumentNullException(nameof(receipt));
        _dateFormat = SupportedDateFormats.IsSupported(dateFormat)
            ? dateFormat!.Trim()
            : SupportedDateFormats.IsoDate;

        CloseCommand = new RelayCommand(_ => CompleteWith(PurchaseReceiptAction.Close));
        ViewPurchaseDetailsCommand = new RelayCommand(
            _ => CompleteWith(PurchaseReceiptAction.ViewPurchaseDetails),
            _ => Receipt.PurchaseId > 0);
        CreateAnotherPurchaseCommand = new RelayCommand(_ => CompleteWith(PurchaseReceiptAction.CreateAnotherPurchase));
    }

    public event EventHandler? CloseRequested;

    public PurchaseReceiptResult Receipt { get; }

    public PurchaseReceiptAction SelectedAction { get; private set; } = PurchaseReceiptAction.Close;

    public string Title => DialogTitle;

    public string Message => ConfirmationMessage;

    public string PurchaseNumber => Receipt.PurchaseNumber;

    public string SupplierName =>
        string.IsNullOrWhiteSpace(Receipt.SupplierName)
            ? $"Supplier #{Receipt.SupplierId}"
            : Receipt.SupplierName;

    public string SupplierInvoiceNumberDisplay =>
        string.IsNullOrWhiteSpace(Receipt.SupplierInvoiceNumber)
            ? "—"
            : Receipt.SupplierInvoiceNumber;

    public string PurchaseDateDisplay =>
        Receipt.PurchaseDate == default
            ? "—"
            : Receipt.PurchaseDate.ToString(_dateFormat);

    public string RecordedByDisplay =>
        string.IsNullOrWhiteSpace(Receipt.RecordedByDisplayName)
            ? "Authenticated Operator"
            : Receipt.RecordedByDisplayName;

    public int ItemCount => Receipt.LineCount;

    public int TotalQuantity => Receipt.TotalUnitsReceived;

    public int CreatedBatchCount => Receipt.CreatedBatchIds.Count;

    public string SubtotalDisplay => PurchaseCalculationService.FormatCurrency(Receipt.SubtotalAmountLkr);

    public string DiscountDisplay => PurchaseCalculationService.FormatCurrency(Receipt.DiscountAmountLkr);

    public string GrandTotalDisplay => PurchaseCalculationService.FormatCurrency(Receipt.TotalAmountLkr);

    public string StatusDisplay => Receipt.Status.ToDbValue();

    public ICommand CloseCommand { get; }

    public ICommand ViewPurchaseDetailsCommand { get; }

    public ICommand CreateAnotherPurchaseCommand { get; }

    private void CompleteWith(PurchaseReceiptAction action)
    {
        SelectedAction = action;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
