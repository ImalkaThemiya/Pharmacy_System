using System.Windows;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels.Sales;
using MediCarePharmacy.Views.Sales.Dialogs;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// WPF implementation of <see cref="IPosDialogService"/> opening Payment Checkout and Customer Invoice dialogs.
/// </summary>
public sealed class PosDialogService : IPosDialogService
{
    public void ShowPaymentPreviewDialog(PaymentPreviewViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        PaymentPreviewDialog dialog = new(viewModel);
        AttachOwner(dialog);
        dialog.ShowDialog();
    }

    public void ShowInvoiceReceiptDialog(SaleInvoiceDto invoice, string? dateFormat = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        InvoiceReceiptViewModel viewModel = new(invoice, dateFormat);
        InvoiceReceiptDialog dialog = new(viewModel);
        AttachOwner(dialog);
        dialog.ShowDialog();
    }

    public void ShowSaleDetailsDialog(SaleDetailsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        SaleDetailsDialog dialog = new(viewModel);
        AttachOwner(dialog);
        dialog.ShowDialog();
    }

    public bool ShowVoidSaleDialog(VoidSaleViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        VoidSaleDialog dialog = new(viewModel);
        AttachOwner(dialog);
        return dialog.ShowDialog() == true || viewModel.VoidCompleted;
    }

    private static void AttachOwner(Window dialog)
    {
        Window? owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsActive)
            ?? Application.Current?.MainWindow;

        if (owner is not null && owner != dialog)
        {
            dialog.Owner = owner;
        }
    }
}
