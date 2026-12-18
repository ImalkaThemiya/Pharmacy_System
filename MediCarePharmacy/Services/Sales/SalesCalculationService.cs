using System.Globalization;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Pure, UI- and database-independent LKR financial calculation service for Member 04.
/// Aligns monetary normalization (<see cref="MidpointRounding.AwayFromZero"/> to 2 decimal places)
/// and <c>DECIMAL(12,2)</c> bounds (<c>9,999,999,999.99</c>) with <c>Database/01_create_schema.sql</c>,
/// <c>Database/BusinessRules.md</c>, and Member 03's <c>PurchaseCalculationService</c>.
/// Never calculates Net Profit because operating expenses are outside the database schema.
/// </summary>
public sealed class SalesCalculationService : ISalesCalculationService
{
    public const decimal MaxDecimalAmountLkr = Sale.MaxDecimalAmountLkr; // 9,999,999,999.99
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

    public decimal CalculateGrossItemAmount(int quantity, decimal unitSellingPrice)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "Quantity must be greater than zero.");
        }

        decimal normalizedPrice = NormalizeMoney(unitSellingPrice);
        return MultiplyAndValidateMoney(quantity, normalizedPrice, "Gross item amount");
    }

    public decimal CalculateItemLineTotal(int quantity, decimal unitSellingPrice, decimal itemDiscountAmount = 0m)
    {
        decimal gross = CalculateGrossItemAmount(quantity, unitSellingPrice);
        decimal normalizedDiscount = NormalizeMoney(itemDiscountAmount);

        if (normalizedDiscount > gross)
        {
            throw new ArgumentOutOfRangeException(
                nameof(itemDiscountAmount),
                itemDiscountAmount,
                $"Item discount ({FormatCurrency(normalizedDiscount)}) cannot exceed gross item amount ({FormatCurrency(gross)}).");
        }

        decimal lineTotal = decimal.Round(gross - normalizedDiscount, 2, RoundingPolicy);
        EnsureWithinNonNegativeBounds(lineTotal, "Item line total");
        return lineTotal;
    }

    /// <summary>
    /// Proportionally allocates a medicine-level item discount across FEFO batch slices using
    /// exact cent-level (0.01 LKR) largest-remainder reconciliation so:
    /// 1. Every allocated slice discount is &gt;= 0.00 and &lt;= slice gross amount.
    /// 2. <c>SUM(allocated) == NormalizeMoney(itemDiscountAmount)</c> with zero rounding discrepancy.
    /// </summary>
    public IReadOnlyList<decimal> AllocateItemDiscountAcrossSlices(
        IReadOnlyList<FefoBatchAllocation> slices,
        decimal itemDiscountAmount)
    {
        ArgumentNullException.ThrowIfNull(slices);
        if (slices.Count == 0)
        {
            throw new ArgumentException("At least one FEFO batch slice is required.", nameof(slices));
        }

        decimal normalizedDiscount = NormalizeMoney(itemDiscountAmount);
        decimal[] sliceGrossAmounts = new decimal[slices.Count];
        decimal totalGross = 0m;

        for (int i = 0; i < slices.Count; i++)
        {
            FefoBatchAllocation slice = slices[i] ?? throw new ArgumentNullException(nameof(slices), "FEFO slice cannot be null.");
            decimal gross = CalculateGrossItemAmount(slice.AllocatedQuantity, slice.UnitSellingPrice);
            sliceGrossAmounts[i] = gross;
            totalGross = AddAndValidateMoney(totalGross, gross, "Combined FEFO line gross amount");
        }

        if (normalizedDiscount > totalGross)
        {
            throw new ArgumentOutOfRangeException(
                nameof(itemDiscountAmount),
                itemDiscountAmount,
                $"Item discount ({FormatCurrency(normalizedDiscount)}) cannot exceed gross line amount ({FormatCurrency(totalGross)}).");
        }

        if (normalizedDiscount == 0m)
        {
            return new decimal[slices.Count];
        }

        if (slices.Count == 1)
        {
            return [normalizedDiscount];
        }

        // Convert to integer cents (0.01 LKR) for exact, drift-free largest-remainder distribution.
        long totalDiscountCents = checked((long)(normalizedDiscount * 100m));
        long[] maxSliceCents = new long[slices.Count];
        long[] allocatedCents = new long[slices.Count];
        decimal[] fractionalRemainders = new decimal[slices.Count];
        long allocatedSum = 0;

        for (int i = 0; i < slices.Count; i++)
        {
            maxSliceCents[i] = checked((long)(sliceGrossAmounts[i] * 100m));
            if (maxSliceCents[i] == 0)
            {
                allocatedCents[i] = 0;
                fractionalRemainders[i] = 0m;
                continue;
            }

            // Compute exact proportional share in cents: (totalDiscountCents * sliceGross) / totalGross
            decimal exactCents = (totalDiscountCents * sliceGrossAmounts[i]) / totalGross;
            long floorCents = Math.Min(maxSliceCents[i], (long)decimal.Floor(exactCents));
            allocatedCents[i] = floorCents;
            allocatedSum += floorCents;
            fractionalRemainders[i] = floorCents < maxSliceCents[i] ? exactCents - floorCents : -1m;
        }

        long remainderCents = totalDiscountCents - allocatedSum;
        if (remainderCents > 0)
        {
            // Distribute remaining cents to slices with largest fractional remainders (tie-break: earliest FEFO slice)
            int[] order = Enumerable.Range(0, slices.Count)
                .OrderByDescending(idx => fractionalRemainders[idx])
                .ThenBy(idx => idx)
                .ToArray();

            while (remainderCents > 0)
            {
                bool progressed = false;
                foreach (int idx in order)
                {
                    if (remainderCents == 0)
                    {
                        break;
                    }

                    if (allocatedCents[idx] < maxSliceCents[idx])
                    {
                        allocatedCents[idx]++;
                        remainderCents--;
                        progressed = true;
                    }
                }

                if (!progressed)
                {
                    break;
                }
            }
        }

        decimal[] result = new decimal[slices.Count];
        for (int i = 0; i < slices.Count; i++)
        {
            result[i] = allocatedCents[i] / 100m;
        }

        return result;
    }

    public SaleLineCalculationResult CalculateLineFromFefoSlices(
        IReadOnlyList<FefoBatchAllocation> slices,
        decimal itemDiscountAmount = 0m)
    {
        ArgumentNullException.ThrowIfNull(slices);
        if (slices.Count == 0)
        {
            throw new ArgumentException("At least one FEFO batch slice is required.", nameof(slices));
        }

        uint medicineId = slices[0].MedicineId;
        if (medicineId == 0)
        {
            throw new ArgumentException("FEFO slice must carry a valid MedicineId.", nameof(slices));
        }

        HashSet<uint> seenBatchIds = new();
        foreach (FefoBatchAllocation slice in slices)
        {
            ArgumentNullException.ThrowIfNull(slice);
            if (slice.MedicineId != medicineId)
            {
                throw new ArgumentException("All FEFO slices in a single line calculation must belong to the same medicine.", nameof(slices));
            }

            if (slice.BatchId == 0)
            {
                throw new ArgumentException("FEFO slice must carry a valid BatchId.", nameof(slices));
            }

            if (!seenBatchIds.Add(slice.BatchId))
            {
                throw new InvalidOperationException(
                    $"Duplicate batch ID {slice.BatchId} detected in FEFO allocation slices (violates uq_sale_items_sale_batch).");
            }
        }

        IReadOnlyList<decimal> allocatedDiscounts = AllocateItemDiscountAcrossSlices(slices, itemDiscountAmount);
        List<FefoPricedSliceResult> pricedSlices = new(slices.Count);

        int totalQty = 0;
        decimal totalGross = 0m;
        decimal totalDiscount = 0m;
        decimal totalNet = 0m;
        decimal totalCogs = 0m;

        for (int i = 0; i < slices.Count; i++)
        {
            FefoBatchAllocation slice = slices[i];
            decimal normalizedPurchasePrice = NormalizeMoney(slice.UnitPurchasePrice);
            decimal normalizedSellingPrice = NormalizeMoney(slice.UnitSellingPrice);
            decimal sliceGross = MultiplyAndValidateMoney(slice.AllocatedQuantity, normalizedSellingPrice, "Batch slice gross amount");
            decimal sliceDiscount = allocatedDiscounts[i];
            decimal sliceLineTotal = decimal.Round(sliceGross - sliceDiscount, 2, RoundingPolicy);
            EnsureWithinNonNegativeBounds(sliceLineTotal, "Batch slice line total");

            decimal sliceCogs = MultiplyAndValidateMoney(slice.AllocatedQuantity, normalizedPurchasePrice, "Batch slice historical COGS");

            pricedSlices.Add(new FefoPricedSliceResult(
                BatchId: slice.BatchId,
                MedicineId: slice.MedicineId,
                BatchNumber: slice.BatchNumber,
                ExpiryDate: slice.ExpiryDate,
                Quantity: slice.AllocatedQuantity,
                UnitPurchasePriceLkr: normalizedPurchasePrice,
                UnitSellingPriceLkr: normalizedSellingPrice,
                GrossAmountLkr: sliceGross,
                AllocatedDiscountLkr: sliceDiscount,
                LineTotalLkr: sliceLineTotal,
                HistoricalCogsLkr: sliceCogs));

            try
            {
                totalQty = checked(totalQty + slice.AllocatedQuantity);
            }
            catch (OverflowException ex)
            {
                throw new OverflowException("Total line quantity exceeds maximum supported integer limit.", ex);
            }

            totalGross = AddAndValidateMoney(totalGross, sliceGross, "Line gross amount");
            totalDiscount = AddAndValidateMoney(totalDiscount, sliceDiscount, "Line discount");
            totalNet = AddAndValidateMoney(totalNet, sliceLineTotal, "Line net total");
            totalCogs = AddAndValidateMoney(totalCogs, sliceCogs, "Line historical COGS");
        }

        return new SaleLineCalculationResult(
            MedicineId: medicineId,
            TotalQuantity: totalQty,
            GrossAmountLkr: totalGross,
            ItemDiscountAmountLkr: totalDiscount,
            NetLineTotalLkr: totalNet,
            HistoricalCogsLkr: totalCogs,
            BatchSlices: pricedSlices);
    }

    public SaleTotalsCalculationResult CalculateInvoiceTotals(
        IEnumerable<SaleLineCalculationResult> lines,
        decimal invoiceDiscountAmount = 0m)
    {
        ArgumentNullException.ThrowIfNull(lines);

        int medicineLineCount = 0;
        int batchSliceCount = 0;
        int totalUnits = 0;
        decimal grossSales = 0m;
        decimal totalItemDiscounts = 0m;
        decimal subtotal = 0m;
        decimal historicalCogs = 0m;
        HashSet<uint> seenBatchIds = new();

        foreach (SaleLineCalculationResult line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            foreach (FefoPricedSliceResult slice in line.BatchSlices)
            {
                if (!seenBatchIds.Add(slice.BatchId))
                {
                    throw new InvalidOperationException(
                        $"Batch ID {slice.BatchId} appears more than once across invoice lines (violates uq_sale_items_sale_batch).");
                }
            }

            try
            {
                totalUnits = checked(totalUnits + line.TotalQuantity);
                batchSliceCount = checked(batchSliceCount + line.BatchSlices.Count);
            }
            catch (OverflowException ex)
            {
                throw new OverflowException("Total invoice quantity exceeds maximum supported integer limit.", ex);
            }

            grossSales = AddAndValidateMoney(grossSales, NormalizeMoney(line.GrossAmountLkr), "Gross sales");
            totalItemDiscounts = AddAndValidateMoney(totalItemDiscounts, NormalizeMoney(line.ItemDiscountAmountLkr), "Item discounts");
            subtotal = AddAndValidateMoney(subtotal, NormalizeMoney(line.NetLineTotalLkr), "Invoice subtotal");
            historicalCogs = AddAndValidateMoney(historicalCogs, NormalizeMoney(line.HistoricalCogsLkr), "Historical COGS");
            medicineLineCount++;
        }

        decimal normalizedInvoiceDiscount = NormalizeMoney(invoiceDiscountAmount);
        if (normalizedInvoiceDiscount > subtotal)
        {
            throw new ArgumentOutOfRangeException(
                nameof(invoiceDiscountAmount),
                invoiceDiscountAmount,
                $"Invoice discount ({FormatCurrency(normalizedInvoiceDiscount)}) cannot exceed invoice subtotal ({FormatCurrency(subtotal)}).");
        }

        decimal totalDiscounts = AddAndValidateMoney(totalItemDiscounts, normalizedInvoiceDiscount, "Total discounts");
        decimal grandTotal = decimal.Round(subtotal - normalizedInvoiceDiscount, 2, RoundingPolicy);
        EnsureWithinNonNegativeBounds(grandTotal, "Final invoice total");

        decimal grossProfit = CalculateGrossProfit(grandTotal, historicalCogs);

        return new SaleTotalsCalculationResult(
            MedicineLineCount: medicineLineCount,
            BatchSliceCount: batchSliceCount,
            TotalUnits: totalUnits,
            GrossSalesBeforeDiscountsLkr: grossSales,
            TotalItemDiscountsLkr: totalItemDiscounts,
            SubtotalAmountLkr: subtotal,
            InvoiceDiscountAmountLkr: normalizedInvoiceDiscount,
            TotalDiscountsLkr: totalDiscounts,
            GrandTotalAmountLkr: grandTotal,
            HistoricalCogsLkr: historicalCogs,
            GrossProfitLkr: grossProfit);
    }

    public decimal CalculatePaymentChange(
        PaymentMethod paymentMethod,
        decimal amountDue,
        decimal amountPaid)
    {
        if (!Enum.IsDefined(paymentMethod))
        {
            throw new ArgumentOutOfRangeException(nameof(paymentMethod), paymentMethod, "Unsupported payment method.");
        }

        decimal normalizedDue = NormalizeMoney(amountDue);
        decimal normalizedPaid = NormalizeMoney(amountPaid);

        if (normalizedPaid < normalizedDue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amountPaid),
                amountPaid,
                $"Amount paid ({FormatCurrency(normalizedPaid)}) cannot be less than amount due ({FormatCurrency(normalizedDue)}).");
        }

        decimal change = decimal.Round(normalizedPaid - normalizedDue, 2, RoundingPolicy);

        if (!paymentMethod.AllowsChange() && change != 0m)
        {
            throw new InvalidOperationException(
                $"Overpayment / change ({FormatCurrency(change)}) is not permitted for {paymentMethod.ToDisplayLabel()} payments. " +
                "Amount paid must equal amount due.");
        }

        EnsureWithinNonNegativeBounds(change, "Payment change");
        return change;
    }

    public PaymentSettlementCalculationResult CalculatePaymentSettlement(
        decimal invoiceTotalDueLkr,
        IReadOnlyList<PaymentSettlementRequest> payments)
    {
        ArgumentNullException.ThrowIfNull(payments);

        decimal normalizedInvoiceTotal = NormalizeMoney(invoiceTotalDueLkr);
        if (payments.Count == 0)
        {
            throw new ArgumentException("At least one payment entry is required to settle a sale.", nameof(payments));
        }

        List<PaymentAllocationResult> allocations = new(payments.Count);
        decimal totalDueAllocated = 0m;
        decimal totalPaid = 0m;
        decimal totalChange = 0m;

        for (int i = 0; i < payments.Count; i++)
        {
            PaymentSettlementRequest entry = payments[i] ?? throw new ArgumentNullException(nameof(payments), "Payment entry cannot be null.");

            decimal normalizedDue = NormalizeMoney(entry.AmountDue);
            decimal normalizedPaid = NormalizeMoney(entry.AmountPaid);

            // In split settlements (more than one payment entry), each row must cover a positive slice.
            if (payments.Count > 1 && normalizedDue <= 0m)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(payments),
                    $"Split payment row #{i + 1} must have an amount due greater than {FormatCurrency(0m)}.");
            }

            decimal change = CalculatePaymentChange(entry.PaymentMethod, normalizedDue, normalizedPaid);

            totalDueAllocated = AddAndValidateMoney(totalDueAllocated, normalizedDue, "Total payment amount due");
            totalPaid = AddAndValidateMoney(totalPaid, normalizedPaid, "Total amount paid");
            totalChange = AddAndValidateMoney(totalChange, change, "Total payment change");

            allocations.Add(new PaymentAllocationResult(
                PaymentMethod: entry.PaymentMethod,
                AmountDueLkr: normalizedDue,
                AmountPaidLkr: normalizedPaid,
                ChangeAmountLkr: change,
                ReferenceNumber: string.IsNullOrWhiteSpace(entry.ReferenceNumber) ? null : entry.ReferenceNumber.Trim()));
        }

        if (totalDueAllocated != normalizedInvoiceTotal)
        {
            throw new InvalidOperationException(
                $"Payment allocations ({FormatCurrency(totalDueAllocated)}) must reconcile exactly with the final invoice total ({FormatCurrency(normalizedInvoiceTotal)}).");
        }

        return new PaymentSettlementCalculationResult(
            TotalAmountDueLkr: totalDueAllocated,
            TotalAmountPaidLkr: totalPaid,
            TotalChangeAmountLkr: totalChange,
            Allocations: allocations);
    }

    public decimal CalculateHistoricalCogs(IEnumerable<(int Quantity, decimal UnitPurchasePrice)> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        decimal totalCogs = 0m;
        foreach ((int quantity, decimal unitPurchasePrice) in items)
        {
            if (quantity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(items), "Sale item quantity must be greater than zero.");
            }

            decimal normalizedCost = NormalizeMoney(unitPurchasePrice);
            decimal lineCogs = MultiplyAndValidateMoney(quantity, normalizedCost, "Historical line COGS");
            totalCogs = AddAndValidateMoney(totalCogs, lineCogs, "Historical COGS");
        }

        return totalCogs;
    }

    public decimal CalculateGrossProfit(decimal netRevenueLkr, decimal historicalCogsLkr)
    {
        decimal normalizedRevenue = NormalizeMoney(netRevenueLkr);
        decimal normalizedCogs = NormalizeMoney(historicalCogsLkr);
        decimal grossProfit = decimal.Round(normalizedRevenue - normalizedCogs, 2, RoundingPolicy);

        if (grossProfit < -MaxDecimalAmountLkr || grossProfit > MaxDecimalAmountLkr)
        {
            throw new OverflowException(
                $"Gross profit exceeds the supported DECIMAL(12,2) magnitude of {FormatCurrency(MaxDecimalAmountLkr)}.");
        }

        return grossProfit;
    }

    public static string FormatCurrency(decimal amount, string? currencyCode = null)
    {
        string code = string.IsNullOrWhiteSpace(currencyCode)
            ? ApplicationSettings.FixedCurrencyCode
            : currencyCode.Trim();
        return amount < 0m
            ? $"-{code} {Math.Abs(amount).ToString("#,##0.00", CultureInfo.InvariantCulture)}"
            : $"{code} {amount.ToString("#,##0.00", CultureInfo.InvariantCulture)}";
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

        if (double.TryParse(trimmed, allowedStyles, CultureInfo.InvariantCulture, out double dbl)
            && !double.IsNaN(dbl)
            && !double.IsInfinity(dbl)
            && Math.Abs(dbl) > (double)decimal.MaxValue)
        {
            isOverflow = true;
        }

        return false;
    }

    private static decimal MultiplyAndValidateMoney(int quantity, decimal normalizedPrice, string label)
    {
        decimal raw;
        try
        {
            raw = checked(quantity * normalizedPrice);
        }
        catch (OverflowException ex)
        {
            throw new OverflowException(
                $"{label} exceeds the maximum supported value of {FormatCurrency(MaxDecimalAmountLkr)}.",
                ex);
        }

        decimal rounded = decimal.Round(raw, 2, RoundingPolicy);
        EnsureWithinNonNegativeBounds(rounded, label);
        return rounded;
    }

    private static decimal AddAndValidateMoney(decimal left, decimal right, string label)
    {
        decimal sum;
        try
        {
            sum = checked(left + right);
        }
        catch (OverflowException ex)
        {
            throw new OverflowException(
                $"{label} exceeds the maximum supported value of {FormatCurrency(MaxDecimalAmountLkr)}.",
                ex);
        }

        EnsureWithinNonNegativeBounds(sum, label);
        return sum;
    }

    private static void EnsureWithinNonNegativeBounds(decimal value, string label)
    {
        if (value < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{label} cannot be negative.");
        }

        if (value > MaxDecimalAmountLkr)
        {
            throw new OverflowException(
                $"{label} exceeds the maximum supported value of {FormatCurrency(MaxDecimalAmountLkr)}.");
        }
    }
}
