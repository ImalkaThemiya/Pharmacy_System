using System.Collections.ObjectModel;
using System.Globalization;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;

namespace MediCarePharmacy.ViewModels.Sales;

/// <summary>
/// Read-only sales history row formatted for <see cref="CustomerDetailsViewModel"/>.
/// </summary>
public sealed record CustomerSaleHistoryRow(
    uint SaleId,
    string InvoiceNumber,
    string SaleDateDisplay,
    string CashierUsername,
    int TotalUnits,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    string TotalAmountDisplay,
    string PaymentMethodsSummary,
    string StatusLabel,
    string StatusBadgeState);

/// <summary>
/// Read-only ViewModel for the Customer Details modal dialog showing profile metadata,
/// status badge, role-scoped sales summary KPIs, and historical sales invoices.
/// </summary>
public sealed class CustomerDetailsViewModel : BaseViewModel
{
    public CustomerDetailsViewModel(
        CustomerDetailsDto details,
        IReadOnlyList<SaleListItem>? salesHistory = null,
        string? dateFormat = null,
        bool isStoreWideHistoryVisible = true)
    {
        ArgumentNullException.ThrowIfNull(details);

        string effectiveDateFormat = SupportedDateFormats.IsSupported(dateFormat)
            ? dateFormat!
            : SupportedDateFormats.IsoDate;

        Customer customer = details.Customer;
        CustomerSalesSummaryDto summary = details.SalesSummary;

        PageTitle = customer.FullName;
        PageSubtitle = string.IsNullOrWhiteSpace(customer.Phone)
            ? $"Customer #{customer.CustomerId} · Registered Profile"
            : $"Customer #{customer.CustomerId} · {customer.Phone}";

        CustomerId = customer.CustomerId;
        FullName = customer.FullName;
        PhoneDisplay = string.IsNullOrWhiteSpace(customer.Phone) ? "Not provided" : customer.Phone;
        EmailDisplay = string.IsNullOrWhiteSpace(customer.Email) ? "Not provided" : customer.Email;
        AddressDisplay = string.IsNullOrWhiteSpace(customer.Address) ? "Not provided" : customer.Address;
        IsActive = customer.IsActive;
        StatusLabel = customer.StatusLabel;
        StatusBadgeState = customer.IsActive ? "Success" : "Neutral";

        CreatedAtDisplay = customer.CreatedAt.ToString($"{effectiveDateFormat} HH:mm", CultureInfo.InvariantCulture);
        UpdatedAtDisplay = customer.UpdatedAt.ToString($"{effectiveDateFormat} HH:mm", CultureInfo.InvariantCulture);

        TotalSaleCount = summary.TotalSaleCount;
        CompletedSaleCount = summary.CompletedSaleCount;
        TotalSpentLkr = summary.TotalSpentLkr;
        TotalSpentDisplay = SalesCalculationService.FormatCurrency(summary.TotalSpentLkr);
        LastSaleDateDisplay = summary.LastSaleDate.HasValue
            ? summary.LastSaleDate.Value.ToString(effectiveDateFormat, CultureInfo.InvariantCulture)
            : "—";

        IsStoreWideHistoryVisible = isStoreWideHistoryVisible;
        SalesSummaryScopeNote = isStoreWideHistoryVisible
            ? "Totals reflect COMPLETED store-wide sales for this customer (VOIDED invoices excluded)."
            : "Role-scoped view: displays only COMPLETED sales you processed for this customer. Store-wide customer totals are restricted to Administrators.";

        SalesHistory = new ObservableCollection<CustomerSaleHistoryRow>(
            (salesHistory ?? Array.Empty<SaleListItem>()).Select(s => new CustomerSaleHistoryRow(
                SaleId: s.SaleId,
                InvoiceNumber: s.InvoiceNumber,
                SaleDateDisplay: s.SaleDate.ToString($"{effectiveDateFormat} HH:mm", CultureInfo.InvariantCulture),
                CashierUsername: s.CashierUsername,
                TotalUnits: s.TotalUnits,
                SubtotalAmountLkr: s.SubtotalAmountLkr,
                DiscountAmountLkr: s.DiscountAmountLkr,
                TotalAmountLkr: s.TotalAmountLkr,
                TotalAmountDisplay: SalesCalculationService.FormatCurrency(s.TotalAmountLkr),
                PaymentMethodsSummary: s.PaymentMethodsSummary,
                StatusLabel: s.StatusLabel,
                StatusBadgeState: s.StatusBadgeState)));
    }

    public uint CustomerId { get; }
    public string FullName { get; }
    public string PhoneDisplay { get; }
    public string EmailDisplay { get; }
    public string AddressDisplay { get; }
    public bool IsActive { get; }
    public string StatusLabel { get; }
    public string StatusBadgeState { get; }
    public string CreatedAtDisplay { get; }
    public string UpdatedAtDisplay { get; }

    public int TotalSaleCount { get; }
    public int CompletedSaleCount { get; }
    public decimal TotalSpentLkr { get; }
    public string TotalSpentDisplay { get; }
    public string LastSaleDateDisplay { get; }
    public bool IsStoreWideHistoryVisible { get; }
    public string SalesSummaryScopeNote { get; }

    public ObservableCollection<CustomerSaleHistoryRow> SalesHistory { get; }

    public bool HasSalesHistory => SalesHistory.Count > 0;

    public bool HasNoSalesHistory => SalesHistory.Count == 0;
}
