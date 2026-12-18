using System.Windows;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels.Sales;
using MediCarePharmacy.Views.Sales.Dialogs;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// WPF implementation of <see cref="IPosDialogService"/> opening the Payment Preview modal dialog.
/// </summary>
public sealed class PosDialogService : IPosDialogService
{
    public void ShowPaymentPreviewDialog(PaymentPreviewViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        PaymentPreviewDialog dialog = new(viewModel);
        Window? owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsActive)
            ?? Application.Current?.MainWindow;

        if (owner is not null && owner != dialog)
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
    }
}
