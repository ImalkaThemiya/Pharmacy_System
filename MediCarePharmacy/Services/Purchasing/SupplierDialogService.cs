using System.Windows;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.Views.Purchasing.Dialogs;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// WPF implementation of <see cref="ISupplierDialogService"/> opening modal supplier dialogs.
/// </summary>
public sealed class SupplierDialogService : ISupplierDialogService
{
    private readonly IDialogService _dialogService;

    public SupplierDialogService()
        : this(new DialogService())
    {
    }

    public SupplierDialogService(IDialogService dialogService)
    {
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
    }

    public bool ShowAddSupplierDialog(ISupplierService supplierService)
    {
        ArgumentNullException.ThrowIfNull(supplierService);

        SupplierFormViewModel viewModel = new(supplierService, SupplierFormMode.Add);
        SupplierFormDialog dialog = new(viewModel, _dialogService);
        AttachOwner(dialog);
        return dialog.ShowDialog() == true;
    }

    public bool ShowEditSupplierDialog(ISupplierService supplierService, Supplier existingSupplier)
    {
        ArgumentNullException.ThrowIfNull(supplierService);
        ArgumentNullException.ThrowIfNull(existingSupplier);

        SupplierFormViewModel viewModel = new(supplierService, SupplierFormMode.Edit, existingSupplier);
        SupplierFormDialog dialog = new(viewModel, _dialogService);
        AttachOwner(dialog);
        return dialog.ShowDialog() == true;
    }

    public void ShowSupplierDetailsDialog(
        SupplierDetailsDto details,
        IReadOnlyList<PurchaseListItem> purchaseHistory,
        string dateFormat,
        Func<uint, Task>? onViewPurchaseDetails = null)
    {
        ArgumentNullException.ThrowIfNull(details);

        SupplierDetailsViewModel viewModel = new(details, purchaseHistory, dateFormat, onViewPurchaseDetails);
        SupplierDetailsDialog dialog = new(viewModel);
        AttachOwner(dialog);
        dialog.ShowDialog();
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
