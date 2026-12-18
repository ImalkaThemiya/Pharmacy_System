using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Modal dialog abstraction for Customer Management (Add, Edit, and Details views).
/// </summary>
public interface ICustomerDialogService
{
    bool ShowAddCustomerDialog(ICustomerService customerService);

    bool ShowEditCustomerDialog(ICustomerService customerService, Customer existingCustomer);

    void ShowCustomerDetailsDialog(
        CustomerDetailsDto details,
        IReadOnlyList<SaleListItem> salesHistory,
        string dateFormat,
        bool isStoreWideHistoryVisible);
}
