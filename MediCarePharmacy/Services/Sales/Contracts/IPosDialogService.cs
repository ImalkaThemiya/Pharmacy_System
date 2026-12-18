using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Modal dialog abstraction for opening the POS Payment Preview dialog.
/// </summary>
public interface IPosDialogService
{
    void ShowPaymentPreviewDialog(PaymentPreviewViewModel viewModel);
}
