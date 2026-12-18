using System.Windows;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels.Sales;
using MediCarePharmacy.Views.Sales.Dialogs;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// WPF implementation of <see cref="ICustomerDialogService"/> opening modal Customer dialogs.
/// </summary>
public sealed class CustomerDialogService : ICustomerDialogService
{
    private readonly IDialogService _dialogService;

    public CustomerDialogService()
        : this(new DialogService())
    {
    }

    public CustomerDialogService(IDialogService dialogService)
    {
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
    }

    public bool ShowAddCustomerDialog(ICustomerService customerService)
    {
        ArgumentNullException.ThrowIfNull(customerService);

        CustomerFormViewModel viewModel = new(customerService, CustomerFormMode.Add);
        CustomerFormDialog dialog = new(viewModel, _dialogService);
        AttachOwner(dialog);
        return dialog.ShowDialog() == true;
    }

    public bool ShowEditCustomerDialog(ICustomerService customerService, Customer existingCustomer)
    {
        ArgumentNullException.ThrowIfNull(customerService);
        ArgumentNullException.ThrowIfNull(existingCustomer);

        CustomerFormViewModel viewModel = new(customerService, CustomerFormMode.Edit, existingCustomer);
        CustomerFormDialog dialog = new(viewModel, _dialogService);
        AttachOwner(dialog);
        return dialog.ShowDialog() == true;
    }

    public void ShowCustomerDetailsDialog(
        CustomerDetailsDto details,
        IReadOnlyList<SaleListItem> salesHistory,
        string dateFormat,
        bool isStoreWideHistoryVisible)
    {
        ArgumentNullException.ThrowIfNull(details);

        CustomerDetailsViewModel viewModel = new(details, salesHistory, dateFormat, isStoreWideHistoryVisible);
        CustomerDetailsDialog dialog = new(viewModel);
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
