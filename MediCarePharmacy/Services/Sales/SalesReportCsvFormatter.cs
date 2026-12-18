using System.Globalization;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Builds CSV export headers and rows for all Member 04 financial reports.
/// Applies strict spreadsheet formula injection neutralization (<c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>,
/// <c>\t</c>, <c>\r</c>, including after leading whitespace) to every untrusted text cell.
/// </summary>
public static class SalesReportCsvFormatter
{
    public static string SanitizeSpreadsheetText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string trimmedStart = value.TrimStart(' ', '\t', '\r', '\n');
        if (trimmedStart.Length > 0 && IsFormulaTrigger(trimmedStart[0]))
        {
            return "'" + value;
        }

        if (IsFormulaTrigger(value[0]))
        {
            return "'" + value;
        }

        return value;
    }

    public static (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildPeriodSalesCsv(
        string reportTitle,
        string dateRangeLabel,
        IReadOnlyList<SalesPeriodReportItem> items,
        string? dateFormat = null)
    {
        string fmt = NormalizeDateFormat(dateFormat);

        string[] headers =
        [
            "Report",
            "Filter Period",
            "Period",
            "Period Start",
            "Period End",
            "Completed Invoices",
            "Units Sold",
            "Gross Sales Before Discounts (LKR)",
            "Item Discounts (LKR)",
            "Invoice Discounts (LKR)",
            "Total Discounts (LKR)",
            "Completed Net Revenue (LKR)",
            "Average Sale Value (LKR)",
            "Historical COGS (LKR)",
            "Gross Profit (LKR)",
            "Gross Margin (%)"
        ];

        string safeTitle = SanitizeSpreadsheetText(reportTitle);
        string safeRange = SanitizeSpreadsheetText(dateRangeLabel);

        List<IReadOnlyList<string?>> rows = new(items.Count);
        foreach (SalesPeriodReportItem item in items)
        {
            rows.Add(
            [
                safeTitle,
                safeRange,
                SanitizeSpreadsheetText(item.PeriodLabel),
                item.PeriodStart.ToString(fmt, CultureInfo.InvariantCulture),
                item.PeriodEnd.ToString(fmt, CultureInfo.InvariantCulture),
                item.CompletedSaleCount.ToString(CultureInfo.InvariantCulture),
                item.TotalUnitsSold.ToString(CultureInfo.InvariantCulture),
                FormatDecimal(item.GrossSalesLkr),
                FormatDecimal(item.ItemDiscountsLkr),
                FormatDecimal(item.InvoiceDiscountsLkr),
                FormatDecimal(item.TotalDiscountsLkr),
                FormatDecimal(item.NetRevenueLkr),
                FormatDecimal(item.AverageSaleValueLkr),
                FormatDecimal(item.HistoricalCogsLkr),
                FormatDecimal(item.GrossProfitLkr),
                FormatDecimal(item.GrossMarginPercent)
            ]);
        }

        return (headers, rows);
    }

    public static (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildMedicineSalesCsv(
        string reportTitle,
        string dateRangeLabel,
        IReadOnlyList<MedicineSalesReportItem> items)
    {
        string[] headers =
        [
            "Report",
            "Filter Period",
            "Medicine Code",
            "Brand Name",
            "Generic Name",
            "Dosage Strength",
            "Unit",
            "Status",
            "Invoices",
            "Units Sold",
            "Gross Line Sales (LKR)",
            "Line Discounts (LKR)",
            "Net Line Sales Before Invoice Discounts (LKR)",
            "Historical COGS (LKR)",
            "Estimated Line Gross Profit (LKR)",
            "Line Margin (%)"
        ];

        string safeTitle = SanitizeSpreadsheetText(reportTitle);
        string safeRange = SanitizeSpreadsheetText(dateRangeLabel);

        List<IReadOnlyList<string?>> rows = new(items.Count);
        foreach (MedicineSalesReportItem m in items)
        {
            rows.Add(
            [
                safeTitle,
                safeRange,
                SanitizeSpreadsheetText(m.MedicineCode),
                SanitizeSpreadsheetText(m.BrandName),
                SanitizeSpreadsheetText(m.GenericName),
                SanitizeSpreadsheetText(m.DosageStrength),
                SanitizeSpreadsheetText(m.UnitOfMeasure),
                m.IsActive ? "Active" : "Inactive",
                m.SaleCount.ToString(CultureInfo.InvariantCulture),
                m.TotalUnitsSold.ToString(CultureInfo.InvariantCulture),
                FormatDecimal(m.GrossSalesLkr),
                FormatDecimal(m.LineDiscountsLkr),
                FormatDecimal(m.NetLineSalesLkr),
                FormatDecimal(m.HistoricalCogsLkr),
                FormatDecimal(m.EstimatedLineGrossProfitLkr),
                FormatDecimal(m.EstimatedLineMarginPercent)
            ]);
        }

        return (headers, rows);
    }

    public static (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildCashierSalesCsv(
        string reportTitle,
        string dateRangeLabel,
        IReadOnlyList<CashierSalesReportItem> items,
        string? dateFormat = null)
    {
        string fmt = NormalizeDateFormat(dateFormat);

        string[] headers =
        [
            "Report",
            "Filter Period",
            "Cashier Username",
            "Cashier Full Name",
            "Status",
            "Completed Invoices",
            "Units Sold",
            "Total Discounts (LKR)",
            "Net Collected Revenue (LKR)",
            "Average Sale Value (LKR)",
            "Last Sale Date"
        ];

        string safeTitle = SanitizeSpreadsheetText(reportTitle);
        string safeRange = SanitizeSpreadsheetText(dateRangeLabel);

        List<IReadOnlyList<string?>> rows = new(items.Count);
        foreach (CashierSalesReportItem c in items)
        {
            rows.Add(
            [
                safeTitle,
                safeRange,
                SanitizeSpreadsheetText(c.CashierUsername),
                SanitizeSpreadsheetText(c.CashierFullName),
                c.IsActive ? "Active" : "Inactive",
                c.CompletedSaleCount.ToString(CultureInfo.InvariantCulture),
                c.TotalUnitsSold.ToString(CultureInfo.InvariantCulture),
                FormatDecimal(c.TotalDiscountsLkr),
                FormatDecimal(c.NetRevenueLkr),
                FormatDecimal(c.AverageSaleValueLkr),
                c.LastSaleDate.HasValue ? c.LastSaleDate.Value.ToString($"{fmt} HH:mm", CultureInfo.InvariantCulture) : string.Empty
            ]);
        }

        return (headers, rows);
    }

    public static (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildPaymentMethodCsv(
        string reportTitle,
        string dateRangeLabel,
        IReadOnlyList<PaymentMethodSummaryItem> items)
    {
        string[] headers =
        [
            "Report",
            "Filter Period",
            "Payment Method",
            "Paid Payment Count",
            "Net Collected Revenue (LKR)",
            "Total Tendered (LKR)",
            "Cash Change Given (Excluded from Revenue) (LKR)",
            "Refunded Payment Count",
            "Refunded Amount (LKR)"
        ];

        string safeTitle = SanitizeSpreadsheetText(reportTitle);
        string safeRange = SanitizeSpreadsheetText(dateRangeLabel);

        List<IReadOnlyList<string?>> rows = new(items.Count);
        foreach (PaymentMethodSummaryItem p in items)
        {
            rows.Add(
            [
                safeTitle,
                safeRange,
                SanitizeSpreadsheetText(p.PaymentMethod.ToDisplayLabel()),
                p.PaymentCount.ToString(CultureInfo.InvariantCulture),
                FormatDecimal(p.NetCollectedLkr),
                FormatDecimal(p.TotalTenderedLkr),
                FormatDecimal(p.TotalChangeGivenLkr),
                p.RefundedPaymentCount.ToString(CultureInfo.InvariantCulture),
                FormatDecimal(p.RefundedAmountLkr)
            ]);
        }

        return (headers, rows);
    }

    public static (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildVoidedTransactionsCsv(
        string reportTitle,
        string dateRangeLabel,
        IReadOnlyList<VoidedSaleReportItem> items,
        string? dateFormat = null)
    {
        string fmt = NormalizeDateFormat(dateFormat);

        string[] headers =
        [
            "Report",
            "Filter Period",
            "Invoice Number",
            "Sale Date",
            "Voided / Updated At",
            "Customer",
            "Cashier",
            "Units",
            "Original Subtotal (LKR)",
            "Original Discount (LKR)",
            "Voided Total (Excluded from Revenue) (LKR)",
            "Refunded Payments",
            "Refunded Amount (LKR)",
            "Notes / Void Reason"
        ];

        string safeTitle = SanitizeSpreadsheetText(reportTitle);
        string safeRange = SanitizeSpreadsheetText(dateRangeLabel);

        List<IReadOnlyList<string?>> rows = new(items.Count);
        foreach (VoidedSaleReportItem v in items)
        {
            rows.Add(
            [
                safeTitle,
                safeRange,
                SanitizeSpreadsheetText(v.InvoiceNumber),
                v.SaleDate.ToString($"{fmt} HH:mm", CultureInfo.InvariantCulture),
                v.VoidedUpdatedAt.ToString($"{fmt} HH:mm", CultureInfo.InvariantCulture),
                SanitizeSpreadsheetText(v.CustomerDisplayName),
                SanitizeSpreadsheetText(v.CashierDisplayName),
                v.TotalUnits.ToString(CultureInfo.InvariantCulture),
                FormatDecimal(v.SubtotalAmountLkr),
                FormatDecimal(v.DiscountAmountLkr),
                FormatDecimal(v.VoidedTotalAmountLkr),
                v.RefundedPaymentCount.ToString(CultureInfo.InvariantCulture),
                FormatDecimal(v.RefundedAmountLkr),
                SanitizeSpreadsheetText(v.Notes)
            ]);
        }

        return (headers, rows);
    }

    private static bool IsFormulaTrigger(char c) =>
        c is '=' or '+' or '-' or '@' or '\t' or '\r';

    private static string FormatDecimal(decimal value) =>
        value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string NormalizeDateFormat(string? dateFormat) =>
        SupportedDateFormats.IsSupported(dateFormat) ? dateFormat!.Trim() : SupportedDateFormats.IsoDate;
}
