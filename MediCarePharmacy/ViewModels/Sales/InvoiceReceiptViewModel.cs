using System.Windows.Documents;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;

namespace MediCarePharmacy.ViewModels.Sales;

/// <summary>
/// ViewModel for the Customer Invoice Preview &amp; Printing dialog backed by persisted
/// <see cref="SaleInvoiceDto"/> data. Printing errors are surfaced cleanly without affecting
/// the committed sale transaction.
/// </summary>
public sealed class InvoiceReceiptViewModel : BaseViewModel
{
    private readonly RelayCommand _closeCommand;
    private string _printStatusMessage = string.Empty;
    private string _printErrorMessage = string.Empty;

    public InvoiceReceiptViewModel(SaleInvoiceDto invoice, string? dateFormat = null)
    {
        Invoice = invoice ?? throw new ArgumentNullException(nameof(invoice));
        DateFormat = SupportedDateFormats.IsSupported(dateFormat) ? dateFormat! : SupportedDateFormats.IsoDate;

        PageTitle = $"Invoice {invoice.Sale.InvoiceNumber}";
        PageSubtitle = $"Committed sale receipt · {invoice.PharmacyName} ({invoice.CurrencyCode})";

        Document = InvoiceDocumentBuilder.BuildFlowDocument(invoice, DateFormat);
        _closeCommand = new RelayCommand(_ => RequestClose?.Invoke(this, EventArgs.Empty));
    }

    public event EventHandler? RequestClose;

    public SaleInvoiceDto Invoice { get; }

    public string DateFormat { get; }

    public FlowDocument Document { get; }

    public string InvoiceNumber => Invoice.Sale.InvoiceNumber;

    public string PrintStatusMessage
    {
        get => _printStatusMessage;
        set
        {
            if (SetProperty(ref _printStatusMessage, value))
            {
                OnPropertyChanged(nameof(HasPrintStatusMessage));
            }
        }
    }

    public bool HasPrintStatusMessage => !string.IsNullOrWhiteSpace(PrintStatusMessage);

    public string PrintErrorMessage
    {
        get => _printErrorMessage;
        set
        {
            if (SetProperty(ref _printErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasPrintErrorMessage));
            }
        }
    }

    public bool HasPrintErrorMessage => !string.IsNullOrWhiteSpace(PrintErrorMessage);

    public ICommand CloseCommand => _closeCommand;

    public FlowDocument CreatePrintableCopy() =>
        InvoiceDocumentBuilder.BuildFlowDocument(Invoice, DateFormat);
}
