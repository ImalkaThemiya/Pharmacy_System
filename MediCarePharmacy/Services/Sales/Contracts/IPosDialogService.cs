using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Modal dialog abstraction for POS Payment Checkout and Customer Invoice Receipt dialogs.
/// </summary>
public interface IPosDialogService
{
    void ShowPaymentPreviewDialog(PaymentPreviewViewModel viewModel);

    void ShowInvoiceReceiptDialog(SaleInvoiceDto invoice, string? dateFormat = null);
}
