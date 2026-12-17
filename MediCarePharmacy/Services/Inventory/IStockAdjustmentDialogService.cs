using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Dialog abstraction for opening the authorized Stock Adjustment modal dialog.
/// </summary>
public interface IStockAdjustmentDialogService
{
    bool ShowStockAdjustmentDialog(
        IInventoryStockService stockService,
        IDialogService dialogService,
        IInventoryAuthorizationProvider authorizationProvider,
        BatchInventoryItem batch);
}
