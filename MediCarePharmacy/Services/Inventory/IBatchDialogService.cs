using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Dialog abstraction for opening the Batch Details &amp; Permissible Edit modal dialog.
/// </summary>
public interface IBatchDialogService
{
    bool ShowBatchDialog(
        IMedicineBatchService batchService,
        BatchDetailItem detail,
        BatchDialogMode mode);
}
