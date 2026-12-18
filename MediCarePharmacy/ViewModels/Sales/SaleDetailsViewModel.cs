using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;

namespace MediCarePharmacy.ViewModels.Sales;

/// <summary>
/// Read-only display row for a single historical line item inside <see cref="SaleDetailsViewModel"/>.
/// Historical acquisition cost and estimated line profit are populated only when the viewer
/// holds <c>Permission.ViewFinancialReports</c>.
/// </summary>
public sealed class SaleDetailsItemRow
{
    public SaleDetailsItemRow(SaleLineDetailsDto line, bool canViewFinancialMargins, string dateFormat)
    {
        ArgumentNullException.ThrowIfNull(line);

        SaleItemId = line.SaleItemId;
        MedicineCode = line.MedicineCode;
        MedicineDisplayName = string.IsNullOrWhiteSpace(line.BrandName)
            ? $"{line.GenericName} {line.DosageStrength}".Trim()
            : $"{line.BrandName} ({line.GenericName} {line.DosageStrength})".Trim();
        BatchNumber = line.BatchNumber;
        ExpiryDateDisplay = FormatDate(line.ExpiryDate, dateFormat);
        Quantity = line.Quantity;
        UnitSellingPriceDisplay = SalesCalculationService.FormatCurrency(line.UnitSellingPriceLkr);
        DiscountDisplay = SalesCalculationService.FormatCurrency(line.DiscountAmountLkr);
        LineTotalDisplay = SalesCalculationService.FormatCurrency(line.LineTotalLkr);
        RequiresPrescription = line.RequiresPrescription;

        if (canViewFinancialMargins)
        {
            decimal lineCost = decimal.Round(line.UnitPurchasePriceLkr * line.Quantity, 2, SalesCalculationService.RoundingPolicy);
            decimal lineGrossProfit = decimal.Round(line.LineTotalLkr - lineCost, 2, SalesCalculationService.RoundingPolicy);
            UnitPurchasePriceDisplay = SalesCalculationService.FormatCurrency(line.UnitPurchasePriceLkr);
            LineCogsDisplay = SalesCalculationService.FormatCurrency(lineCost);
            LineGrossProfitDisplay = SalesCalculationService.FormatCurrency(lineGrossProfit);
        }
        else
        {
            UnitPurchasePriceDisplay = string.Empty;
            LineCogsDisplay = string.Empty;
            LineGrossProfitDisplay = string.Empty;
        }
    }

    public uint SaleItemId { get; }
    public string MedicineCode { get; }
    public string MedicineDisplayName { get; }
    public string BatchNumber { get; }
    public string ExpiryDateDisplay { get; }
    public int Quantity { get; }
    public string UnitSellingPriceDisplay { get; }
    public string DiscountDisplay { get; }
    public string LineTotalDisplay { get; }
    public bool RequiresPrescription { get; }

    // Administrator-only (Permission.ViewFinancialReports)
    public string UnitPurchasePriceDisplay { get; }
    public string LineCogsDisplay { get; }
    public string LineGrossProfitDisplay { get; }

    private static string FormatDate(DateOnly date, string dateFormat)
    {
        try
        {
            return date.ToString(string.IsNullOrWhiteSpace(dateFormat) ? "yyyy-MM-dd" : dateFormat, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }
}

/// <summary>
/// Read-only display row for a persisted payment record inside <see cref="SaleDetailsViewModel"/>.
/// </summary>
public sealed class SaleDetailsPaymentRow
{
    public SaleDetailsPaymentRow(SalePaymentDetailsDto payment, string dateFormat)
    {
        ArgumentNullException.ThrowIfNull(payment);

        PaymentId = payment.PaymentId;
        MethodDisplay = payment.PaymentMethod.ToDisplayLabel();
        AmountDueDisplay = SalesCalculationService.FormatCurrency(payment.AmountDueLkr);
        AmountPaidDisplay = SalesCalculationService.FormatCurrency(payment.AmountPaidLkr);
        ChangeDisplay = SalesCalculationService.FormatCurrency(payment.ChangeAmountLkr);
        ReferenceDisplay = string.IsNullOrWhiteSpace(payment.ReferenceNumber) ? "—" : payment.ReferenceNumber.Trim();
        StatusLabel = payment.PaymentStatus.ToDisplayLabel();
        StatusBadgeState = payment.PaymentStatus == PaymentStatus.Paid ? "Success" : "Error";
        PaymentDateDisplay = FormatDateTime(payment.PaymentDate, dateFormat);
        ReceivedByUsername = payment.ReceivedByUsername;
    }

    public uint PaymentId { get; }
    public string MethodDisplay { get; }
    public string AmountDueDisplay { get; }
    public string AmountPaidDisplay { get; }
    public string ChangeDisplay { get; }
    public string ReferenceDisplay { get; }
    public string StatusLabel { get; }
    public string StatusBadgeState { get; }
    public string PaymentDateDisplay { get; }
    public string ReceivedByUsername { get; }

    private static string FormatDateTime(DateTime dt, string dateFormat)
    {
        string fmt = string.IsNullOrWhiteSpace(dateFormat) ? "yyyy-MM-dd" : dateFormat;
        try
        {
            return dt.ToString($"{fmt} HH:mm", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
    }
}

/// <summary>
/// Read-only ViewModel for the Sale Details modal dialog (<see cref="MediCarePharmacy.Views.Sales.Dialogs.SaleDetailsDialog"/>).
/// Populated directly from persisted MySQL records. Historical acquisition cost and gross profit
/// are strictly restricted to users with <c>Permission.ViewFinancialReports</c>.
/// </summary>
public sealed class SaleDetailsViewModel : BaseViewModel
{
    private readonly Func<uint, Task>? _onReprintInvoice;
    private readonly AsyncRelayCommand _reprintInvoiceCommand;
    private string _reprintErrorMessage = string.Empty;

    public SaleDetailsViewModel(
        SaleDetailsDto sale,
        bool canViewFinancialMargins,
        string? dateFormat = null,
        Func<uint, Task>? onReprintInvoice = null)
    {
        Sale = sale ?? throw new ArgumentNullException(nameof(sale));
        CanViewFinancialMargins = canViewFinancialMargins;
        _onReprintInvoice = onReprintInvoice;

        string fmt = string.IsNullOrWhiteSpace(dateFormat) ? "yyyy-MM-dd" : dateFormat;

        PageTitle = $"Sale Details — {sale.InvoiceNumber}";
        PageSubtitle = sale.Status == SaleStatus.Voided
            ? "VOIDED historical transaction record (read-only audit view)."
            : "Read-only historical transaction breakdown loaded from persisted MySQL records.";

        InvoiceNumber = sale.InvoiceNumber;
        StatusLabel = sale.Status.ToDisplayLabel();
        StatusBadgeState = sale.Status == SaleStatus.Completed ? "Success" : "Error";
        IsVoided = sale.Status == SaleStatus.Voided;

        SaleDateDisplay = FormatDateTime(sale.SaleDate, fmt);
        CreatedAtDisplay = FormatDateTime(sale.CreatedAt, fmt);
        UpdatedAtDisplay = FormatDateTime(sale.UpdatedAt, fmt);

        CashierDisplay = string.IsNullOrWhiteSpace(sale.CashierFullName)
            ? sale.CashierUsername
            : $"{sale.CashierFullName} ({sale.CashierUsername})";

        IsWalkInCustomer = !sale.CustomerId.HasValue;
        CustomerNameDisplay = string.IsNullOrWhiteSpace(sale.CustomerName)
            ? "Walk-In Customer"
            : sale.CustomerName;
        CustomerPhoneDisplay = string.IsNullOrWhiteSpace(sale.CustomerPhone) ? "—" : sale.CustomerPhone;
        CustomerStatusLabel = !sale.CustomerId.HasValue
            ? "Walk-In"
            : (sale.CustomerIsActive == false ? "Inactive" : "Active");
        CustomerStatusBadgeState = !sale.CustomerId.HasValue
            ? "Neutral"
            : (sale.CustomerIsActive == false ? "Warning" : "Success");

        NotesDisplay = string.IsNullOrWhiteSpace(sale.Notes) ? "No transaction notes recorded." : sale.Notes;

        Items = sale.Items
            .Select(i => new SaleDetailsItemRow(i, canViewFinancialMargins, fmt))
            .ToArray();
        Payments = sale.Payments
            .Select(p => new SaleDetailsPaymentRow(p, fmt))
            .ToArray();

        TotalLineItems = Items.Count;
        TotalUnits = sale.Items.Sum(i => i.Quantity);

        decimal totalItemDiscounts = sale.Items.Sum(i => i.DiscountAmountLkr);
        decimal totalPaid = sale.Payments.Sum(p => p.AmountPaidLkr);
        decimal totalChange = sale.Payments.Sum(p => p.ChangeAmountLkr);

        SubtotalDisplay = SalesCalculationService.FormatCurrency(sale.SubtotalAmountLkr);
        ItemDiscountsDisplay = SalesCalculationService.FormatCurrency(totalItemDiscounts);
        InvoiceDiscountDisplay = SalesCalculationService.FormatCurrency(sale.DiscountAmountLkr);
        GrandTotalDisplay = SalesCalculationService.FormatCurrency(sale.TotalAmountLkr);
        TotalPaidDisplay = SalesCalculationService.FormatCurrency(totalPaid);
        TotalChangeDisplay = SalesCalculationService.FormatCurrency(totalChange);

        if (canViewFinancialMargins)
        {
            HistoricalCogsLkr = decimal.Round(
                sale.Items.Sum(i => i.UnitPurchasePriceLkr * i.Quantity),
                2,
                SalesCalculationService.RoundingPolicy);

            GrossProfitLkr = sale.Status == SaleStatus.Completed
                ? decimal.Round(sale.TotalAmountLkr - HistoricalCogsLkr, 2, SalesCalculationService.RoundingPolicy)
                : 0.00m;

            decimal marginPct = sale.Status == SaleStatus.Completed && sale.TotalAmountLkr > 0m
                ? decimal.Round((GrossProfitLkr / sale.TotalAmountLkr) * 100m, 2, SalesCalculationService.RoundingPolicy)
                : 0.00m;

            HistoricalCogsDisplay = SalesCalculationService.FormatCurrency(HistoricalCogsLkr);
            GrossProfitDisplay = sale.Status == SaleStatus.Completed
                ? SalesCalculationService.FormatCurrency(GrossProfitLkr)
                : "LKR 0.00 (Voided)";
            GrossMarginPercentDisplay = sale.Status == SaleStatus.Completed
                ? $"{marginPct:0.00}%"
                : "Excluded (Voided)";
        }
        else
        {
            HistoricalCogsLkr = 0m;
            GrossProfitLkr = 0m;
            HistoricalCogsDisplay = string.Empty;
            GrossProfitDisplay = string.Empty;
            GrossMarginPercentDisplay = string.Empty;
        }

        _reprintInvoiceCommand = new AsyncRelayCommand(
            ExecuteReprintInvoiceAsync,
            () => _onReprintInvoice is not null && !IsBusy);
    }

    public SaleDetailsDto Sale { get; }
    public bool CanViewFinancialMargins { get; }
    public bool IsVoided { get; }

    public string InvoiceNumber { get; }
    public string StatusLabel { get; }
    public string StatusBadgeState { get; }
    public string SaleDateDisplay { get; }
    public string CreatedAtDisplay { get; }
    public string UpdatedAtDisplay { get; }
    public string CashierDisplay { get; }

    public bool IsWalkInCustomer { get; }
    public string CustomerNameDisplay { get; }
    public string CustomerPhoneDisplay { get; }
    public string CustomerStatusLabel { get; }
    public string CustomerStatusBadgeState { get; }
    public string NotesDisplay { get; }

    public IReadOnlyList<SaleDetailsItemRow> Items { get; }
    public IReadOnlyList<SaleDetailsPaymentRow> Payments { get; }
    public bool HasItems => Items.Count > 0;
    public bool HasPayments => Payments.Count > 0;
    public int TotalLineItems { get; }
    public int TotalUnits { get; }

    public string SubtotalDisplay { get; }
    public string ItemDiscountsDisplay { get; }
    public string InvoiceDiscountDisplay { get; }
    public string GrandTotalDisplay { get; }
    public string TotalPaidDisplay { get; }
    public string TotalChangeDisplay { get; }

    // Administrator-only financial margin indicators (Permission.ViewFinancialReports)
    public decimal HistoricalCogsLkr { get; }
    public decimal GrossProfitLkr { get; }
    public string HistoricalCogsDisplay { get; }
    public string GrossProfitDisplay { get; }
    public string GrossMarginPercentDisplay { get; }

    public bool CanReprintInvoice => _onReprintInvoice is not null;

    public string ReprintErrorMessage
    {
        get => _reprintErrorMessage;
        private set
        {
            if (SetProperty(ref _reprintErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasReprintError));
            }
        }
    }

    public bool HasReprintError => !string.IsNullOrWhiteSpace(ReprintErrorMessage);

    public ICommand ReprintInvoiceCommand => _reprintInvoiceCommand;

    private async Task ExecuteReprintInvoiceAsync()
    {
        if (_onReprintInvoice is null)
        {
            return;
        }

        try
        {
            IsBusy = true;
            ReprintErrorMessage = string.Empty;
            _reprintInvoiceCommand.RaiseCanExecuteChanged();
            await _onReprintInvoice(Sale.SaleId);
        }
        catch (Exception ex)
        {
            ReprintErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            _reprintInvoiceCommand.RaiseCanExecuteChanged();
        }
    }

    private static string FormatDateTime(DateTime dt, string dateFormat)
    {
        try
        {
            return dt.ToString($"{dateFormat} HH:mm", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
