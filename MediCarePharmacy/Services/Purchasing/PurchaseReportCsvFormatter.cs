using System.Globalization;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Builds CSV headers and formula-injection-safe rows for Member 03 Purchase &amp; Supplier Reports
/// before delegating UTF-8 BOM RFC-4180 writing to Member 02's <c>ICsvExportService</c>.
/// </summary>
public static class PurchaseReportCsvFormatter
{
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>
    /// Neutralizes spreadsheet formula injection (CSV/DDE injection) on untrusted text cells
    /// by prefixing a leading single quote (<c>'</c>) when the cell starts with (or begins after
    /// leading whitespace with) <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, <c>\t</c>, or <c>\r</c>.
    /// </summary>
    public static string SanitizeTextCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string trimmedStart = value.TrimStart(' ');
        if (value.Length > 0 && FormulaTriggerChars.Contains(value[0]))
        {
            return "'" + value;
        }

        if (trimmedStart.Length > 0 && FormulaTriggerChars.Contains(trimmedStart[0]))
        {
            return "'" + value;
        }

        return value;
    }

    public static (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildPeriodReport(
        IReadOnlyList<PurchasePeriodReportItem> items,
        PurchaseReportGranularity granularity)
    {
        string periodColumn = granularity == PurchaseReportGranularity.Monthly ? "Month" : "Date";
        string[] headers =
        [
            periodColumn,
            "Period Start",
            "Period End",
            "Received Purchases",
            "Total Purchased Quantity",
            "Gross Cost Before Discounts (LKR)",
            "Total Discounts (LKR)",
            "Net Purchase Expenditure (LKR)"
        ];

        List<IReadOnlyList<string?>> rows = new(items.Count);
        foreach (PurchasePeriodReportItem item in items)
        {
            rows.Add(
            [
                SanitizeTextCell(item.PeriodLabel),
                item.PeriodStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                item.PeriodEndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                item.PurchaseCount.ToString(CultureInfo.InvariantCulture),
                item.TotalUnitsPurchased.ToString(CultureInfo.InvariantCulture),
                item.GrossLineExpenditureLkr.ToString("0.00", CultureInfo.InvariantCulture),
                item.TotalDiscountsLkr.ToString("0.00", CultureInfo.InvariantCulture),
                item.NetPurchaseExpenditureLkr.ToString("0.00", CultureInfo.InvariantCulture)
            ]);
        }

        return (headers, rows);
    }

    public static (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildSupplierReport(
        IReadOnlyList<SupplierPurchaseReportItem> items,
        string? dateFormat = null)
    {
        string fmt = SupportedDateFormats.IsSupported(dateFormat)
            ? dateFormat!.Trim()
            : SupportedDateFormats.IsoDate;

        string[] headers =
        [
            "Supplier Code",
            "Supplier Name",
            "Supplier Status",
            "Total Received Purchases",
            "Total Supplied Quantity",
            "Gross Cost (LKR)",
            "Total Discounts (LKR)",
            "Total Purchase Expenditure (LKR)",
            "Last Purchase Date"
        ];

        List<IReadOnlyList<string?>> rows = new(items.Count);
        foreach (SupplierPurchaseReportItem item in items)
        {
            rows.Add(
            [
                SanitizeTextCell(item.SupplierCode),
                SanitizeTextCell(item.SupplierName),
                item.IsActive ? "Active" : "Inactive",
                item.PurchaseCount.ToString(CultureInfo.InvariantCulture),
                item.TotalUnitsPurchased.ToString(CultureInfo.InvariantCulture),
                item.GrossLineExpenditureLkr.ToString("0.00", CultureInfo.InvariantCulture),
                item.TotalDiscountsLkr.ToString("0.00", CultureInfo.InvariantCulture),
                item.NetPurchaseExpenditureLkr.ToString("0.00", CultureInfo.InvariantCulture),
                item.LastPurchaseDate.HasValue
                    ? item.LastPurchaseDate.Value.ToString(fmt, CultureInfo.InvariantCulture)
                    : string.Empty
            ]);
        }

        return (headers, rows);
    }

    public static (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildMedicineReport(
        IReadOnlyList<MedicinePurchaseReportItem> items)
    {
        string[] headers =
        [
            "Medicine Code",
            "Brand Name",
            "Generic Name",
            "Dosage Strength",
            "Unit of Measure",
            "Medicine Status",
            "Received Purchases",
            "Received Batches",
            "Total Purchased Quantity",
            "Weighted Average Unit Cost (LKR)",
            "Total Purchase Cost Before Discounts (LKR)"
        ];

        List<IReadOnlyList<string?>> rows = new(items.Count);
        foreach (MedicinePurchaseReportItem item in items)
        {
            rows.Add(
            [
                SanitizeTextCell(item.MedicineCode),
                SanitizeTextCell(item.BrandName),
                SanitizeTextCell(item.GenericName),
                SanitizeTextCell(item.DosageStrength),
                SanitizeTextCell(item.UnitOfMeasure),
                item.IsActive ? "Active" : "Inactive",
                item.PurchaseCount.ToString(CultureInfo.InvariantCulture),
                item.BatchCount.ToString(CultureInfo.InvariantCulture),
                item.TotalUnitsPurchased.ToString(CultureInfo.InvariantCulture),
                item.AverageUnitCostLkr.ToString("0.00", CultureInfo.InvariantCulture),
                item.GrossLineExpenditureLkr.ToString("0.00", CultureInfo.InvariantCulture)
            ]);
        }

        return (headers, rows);
    }
}
