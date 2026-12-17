using System.Windows;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.Views.Inventory.Dialogs;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// WPF implementation of <see cref="IStockAdjustmentDialogService"/>.
/// </summary>
public sealed class StockAdjustmentDialogService : IStockAdjustmentDialogService
{
    public bool ShowStockAdjustmentDialog(
        IInventoryStockService stockService,
        IDialogService dialogService,
        IInventoryAuthorizationProvider authorizationProvider,
        BatchInventoryItem batch)
    {
        StockAdjustmentViewModel viewModel = new(stockService, dialogService, authorizationProvider, batch);
        StockAdjustmentDialog dialog = new(viewModel);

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
