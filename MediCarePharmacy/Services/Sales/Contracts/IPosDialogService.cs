using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Modal dialog abstraction for POS Payment Checkout, Customer Invoice Receipt,
/// Sale Details, and Administrator-only Full-Sale Void dialogs.
/// </summary>
public interface IPosDialogService
{
    void ShowPaymentPreviewDialog(PaymentPreviewViewModel viewModel);

    void ShowInvoiceReceiptDialog(SaleInvoiceDto invoice, string? dateFormat = null);

    void ShowSaleDetailsDialog(SaleDetailsViewModel viewModel);

    bool ShowVoidSaleDialog(VoidSaleViewModel viewModel);
}
