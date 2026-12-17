using System.Globalization;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Pure, UI- and database-independent LKR calculation service for supplier purchases.
/// Aligns monetary normalization (<see cref="MidpointRounding.AwayFromZero"/> to 2 decimal places)
/// and <c>DECIMAL(12,2)</c> bounds with <c>Database/01_create_schema.sql</c>, <c>Database/BusinessRules.md</c>,
/// and Member 02's <c>InventoryStockService</c>.
/// </summary>
public sealed class PurchaseCalculationService
{
    public const decimal MaxDecimalAmountLkr = Purchase.MaxDecimalAmountLkr; // 9,999,999,999.99
    public const MidpointRounding RoundingPolicy = MidpointRounding.AwayFromZero;

    public decimal NormalizeMoney(decimal amount)
    {
        decimal rounded = decimal.Round(amount, 2, RoundingPolicy);
        if (rounded < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Monetary amounts cannot be negative.");
        }

        if (rounded > MaxDecimalAmountLkr)
        {
            throw new OverflowException(
                $"Monetary amount exceeds the maximum supported value of {FormatCurrency(MaxDecimalAmountLkr)}.");
        }

        return rounded;
    }

    public decimal CalculateLineTotal(int quantity, decimal unitPurchasePrice)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "Quantity must be greater than zero.");
        }

        decimal normalizedUnitPurchasePrice = NormalizeMoney(unitPurchasePrice);

        decimal rawTotal;
        try
        {
            rawTotal = checked(quantity * normalizedUnitPurchasePrice);
        }
        catch (OverflowException ex)
        {
            throw new OverflowException(
                $"Line total exceeds the maximum supported value of {FormatCurrency(MaxDecimalAmountLkr)}.",
                ex);
        }

        decimal lineTotal = decimal.Round(rawTotal, 2, RoundingPolicy);
        if (lineTotal > MaxDecimalAmountLkr)
        {
            throw new OverflowException(
                $"Line total exceeds the maximum supported value of {FormatCurrency(MaxDecimalAmountLkr)}.");
        }

        return lineTotal;
    }

    public PurchaseLineCalculationResult CalculateLine(
        int quantity,
        decimal unitPurchasePrice,
        decimal unitSellingPrice)
    {
        decimal normalizedPurchasePrice = NormalizeMoney(unitPurchasePrice);
        decimal normalizedSellingPrice = NormalizeMoney(unitSellingPrice);
        decimal lineTotal = CalculateLineTotal(quantity, normalizedPurchasePrice);

        return new PurchaseLineCalculationResult(
            NormalizedUnitPurchasePriceLkr: normalizedPurchasePrice,
            NormalizedUnitSellingPriceLkr: normalizedSellingPrice,
            LineTotalLkr: lineTotal);
    }

    public PurchaseSummaryCalculationResult CalculateSummary(
        IEnumerable<PurchaseLineRequest> items,
        decimal discountAmount = 0m)
    {
        ArgumentNullException.ThrowIfNull(items);

        int lineCount = 0;
        int totalQuantity = 0;
        decimal subtotal = 0m;

        foreach (PurchaseLineRequest item in items)
        {
            ArgumentNullException.ThrowIfNull(item);

            decimal lineTotal = CalculateLineTotal(item.Quantity, item.UnitPurchasePrice);

            try
            {
                totalQuantity = checked(totalQuantity + item.Quantity);
            }
            catch (OverflowException ex)
            {
                throw new OverflowException(
                    "Total purchased quantity exceeds the maximum supported integer limit.",
                    ex);
            }

            try
            {
                subtotal = checked(subtotal + lineTotal);
            }
            catch (OverflowException ex)
            {
                throw new OverflowException(
                    $"Subtotal exceeds the maximum supported value of {FormatCurrency(MaxDecimalAmountLkr)}.",
                    ex);
            }

            if (subtotal > MaxDecimalAmountLkr)
            {
                throw new OverflowException(
                    $"Subtotal exceeds the maximum supported value of {FormatCurrency(MaxDecimalAmountLkr)}.");
            }

            lineCount++;
        }

        decimal normalizedDiscount = NormalizeMoney(discountAmount);
        if (normalizedDiscount > subtotal)
        {
            throw new ArgumentOutOfRangeException(
                nameof(discountAmount),
                discountAmount,
                $"Discount ({FormatCurrency(normalizedDiscount)}) cannot exceed the subtotal ({FormatCurrency(subtotal)}).");
        }

        decimal grandTotal = decimal.Round(subtotal - normalizedDiscount, 2, RoundingPolicy);
        if (grandTotal < 0m || grandTotal > MaxDecimalAmountLkr)
        {
            throw new OverflowException(
                $"Grand total must be between {FormatCurrency(0m)} and {FormatCurrency(MaxDecimalAmountLkr)}.");
        }

        return new PurchaseSummaryCalculationResult(
            TotalLineItems: lineCount,
            TotalQuantity: totalQuantity,
            SubtotalAmountLkr: subtotal,
            NormalizedDiscountAmountLkr: normalizedDiscount,
            GrandTotalAmountLkr: grandTotal);
    }

    public PurchaseTotalsDto ToTotalsDto(PurchaseSummaryCalculationResult summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return new PurchaseTotalsDto(
            SubtotalAmountLkr: summary.SubtotalAmountLkr,
            DiscountAmountLkr: summary.NormalizedDiscountAmountLkr,
            TotalAmountLkr: summary.GrandTotalAmountLkr);
    }

    public static string FormatCurrency(decimal amount, string? currencyCode = null)
    {
        string code = string.IsNullOrWhiteSpace(currencyCode)
            ? ApplicationSettings.FixedCurrencyCode
            : currencyCode.Trim();
        return $"{code} {amount.ToString("#,##0.00", CultureInfo.InvariantCulture)}";
    }

    public static bool TryParsePositiveInt(string? rawInput, out int value, out bool isOverflow, out bool isFractional)
    {
        value = 0;
        isOverflow = false;
        isFractional = false;

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        string trimmed = rawInput.Trim();

        if (int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int parsed))
        {
            value = parsed;
            return true;
        }

        // Detect integer overflow on whole-number strings (e.g. 999999999999)
        if (decimal.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal decValue))
        {
            if (decimal.Truncate(decValue) != decValue)
            {
                isFractional = true;
                return false;
            }

            if (decValue > int.MaxValue || decValue < int.MinValue)
            {
                isOverflow = true;
                return false;
            }
        }

        return false;
    }

    public static bool TryParseDecimalInput(string? rawInput, out decimal value, out bool isOverflow)
    {
        value = 0m;
        isOverflow = false;

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        string trimmed = rawInput.Trim();

        // Allow standard numeric input with optional sign, thousands separator, and decimal point.
        // Reject currency symbols or alphabetic suffixes so formatted currency strings are never used in arithmetic.
        const NumberStyles allowedStyles =
            NumberStyles.AllowLeadingSign |
            NumberStyles.AllowDecimalPoint |
            NumberStyles.AllowThousands;

        if (decimal.TryParse(trimmed, allowedStyles, CultureInfo.InvariantCulture, out decimal invariantParsed))
        {
            value = invariantParsed;
            return true;
        }

        if (decimal.TryParse(trimmed, allowedStyles, CultureInfo.CurrentCulture, out decimal currentParsed))
        {
            value = currentParsed;
            return true;
        }

        // Distinguish decimal overflow (very large numeric literal) from syntax errors
        if (double.TryParse(trimmed, allowedStyles, CultureInfo.InvariantCulture, out double dbl)
            && !double.IsNaN(dbl)
            && !double.IsInfinity(dbl)
            && Math.Abs(dbl) > (double)decimal.MaxValue)
        {
            isOverflow = true;
        }

        return false;
    }
}
