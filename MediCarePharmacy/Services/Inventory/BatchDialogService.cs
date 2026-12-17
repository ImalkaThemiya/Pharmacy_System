using System.Windows;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.Views.Inventory.Dialogs;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// WPF implementation of <see cref="IBatchDialogService"/>.
/// </summary>
public sealed class BatchDialogService : IBatchDialogService
{
    public bool ShowBatchDialog(
        IMedicineBatchService batchService,
        BatchDetailItem detail,
        BatchDialogMode mode)
    {
        BatchDetailsViewModel viewModel = new(batchService, detail, mode);
        BatchDetailsDialog dialog = new(viewModel);

        Window? owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsActive)
            ?? Application.Current?.MainWindow;

        if (owner is not null && owner != dialog)
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }
}
