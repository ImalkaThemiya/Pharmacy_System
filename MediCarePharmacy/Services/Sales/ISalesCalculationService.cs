using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Pure, UI- and database-independent LKR financial calculation contract for Member 04.
/// Uses C# <see cref="decimal"/> exclusively (<see cref="MidpointRounding.AwayFromZero"/>,
/// 2 decimal places, bounded to MySQL <c>DECIMAL(12,2)</c>).
/// </summary>
public interface ISalesCalculationService
{
    decimal NormalizeMoney(decimal amount);

    decimal CalculateGrossItemAmount(int quantity, decimal unitSellingPrice);

    decimal CalculateItemLineTotal(int quantity, decimal unitSellingPrice, decimal itemDiscountAmount = 0m);

    /// <summary>
    /// Distributes a medicine-level item discount across multiple FEFO batch slices such that
    /// every slice discount is non-negative, does not exceed the slice gross amount, and the sum
    /// of allocated discounts reconciles <b>exactly</b> to the normalized item discount with zero rounding drift.
    /// </summary>
    IReadOnlyList<decimal> AllocateItemDiscountAcrossSlices(
        IReadOnlyList<FefoBatchAllocation> slices,
        decimal itemDiscountAmount);

    /// <summary>
    /// Calculates exact gross sales, reconciled slice discounts, net line totals, and historical COGS
    /// for a medicine line fulfilled from one or more FEFO batches with potentially distinct prices.
    /// </summary>
    SaleLineCalculationResult CalculateLineFromFefoSlices(
        IReadOnlyList<FefoBatchAllocation> slices,
        decimal itemDiscountAmount = 0m);

    /// <summary>
    /// Calculates invoice subtotal, invoice-level discount, final grand total, historical COGS,
    /// and Gross Profit (<c>GrandTotal - HistoricalCogs</c>). Never calculates Net Profit.
    /// </summary>
    SaleTotalsCalculationResult CalculateInvoiceTotals(
        IEnumerable<SaleLineCalculationResult> lines,
        decimal invoiceDiscountAmount = 0m);

    /// <summary>
    /// Calculates payment change (<c>AmountPaid - AmountDue</c>).
    /// Rejects underpayments and rejects non-zero change for non-cash methods.
    /// </summary>
    decimal CalculatePaymentChange(
        PaymentMethod paymentMethod,
        decimal amountDue,
        decimal amountPaid);

    /// <summary>
    /// Validates and calculates single or split payment settlements, enforcing exact reconciliation
    /// between <c>SUM(AmountDue)</c> and <paramref name="invoiceTotalDueLkr"/>.
    /// </summary>
    PaymentSettlementCalculationResult CalculatePaymentSettlement(
        decimal invoiceTotalDueLkr,
        IReadOnlyList<PaymentSettlementRequest> payments);

    decimal CalculateHistoricalCogs(IEnumerable<(int Quantity, decimal UnitPurchasePrice)> items);

    /// <summary>
    /// Computes Gross Profit (<c>netRevenueLkr - historicalCogsLkr</c>). May be negative when
    /// discounts reduce revenue below historical acquisition cost.
    /// </summary>
    decimal CalculateGrossProfit(decimal netRevenueLkr, decimal historicalCogsLkr);
}
