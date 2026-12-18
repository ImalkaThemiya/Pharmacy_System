using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Non-mutating POS cart &amp; FEFO allocation preview service.
/// Delegates live FEFO batch lookup and planning exclusively to Member 02's
/// <see cref="IInventoryStockService"/> and monetary calculations to
/// <see cref="ISalesCalculationService"/>. Never modifies <c>medicine_batches</c>
/// or <c>stock_movements</c>.
/// </summary>
public sealed class PosCartService
{
    private readonly IInventoryStockService _inventoryStockService;
    private readonly ISalesCalculationService _calculationService;

    public PosCartService(
        IInventoryStockService inventoryStockService,
        ISalesCalculationService? calculationService = null)
    {
        _inventoryStockService = inventoryStockService ?? throw new ArgumentNullException(nameof(inventoryStockService));
        _calculationService = calculationService ?? new SalesCalculationService();
    }

    /// <summary>
    /// Formats live FEFO selling price information for a sellable catalog medicine
    /// (e.g., <c>LKR 7.00</c> or <c>LKR 7.00 – 7.50</c> when multiple FEFO batches carry different prices).
    /// </summary>
    public async Task<(int SellableQuantity, string PriceSummaryDisplay, decimal? EarliestBatchPrice)> GetSellablePricingPreviewAsync(
        uint medicineId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<BatchInventoryItem> batches = await _inventoryStockService
            .GetSellableBatchesFefoAsync(medicineId, cancellationToken)
            .ConfigureAwait(false);

        if (batches.Count == 0)
        {
            return (0, "Unavailable", null);
        }

        int sellableTotal = batches.Sum(b => b.AvailableQuantity);
        decimal minPrice = batches.Min(b => b.SellingPrice);
        decimal maxPrice = batches.Max(b => b.SellingPrice);
        decimal earliestPrice = batches[0].SellingPrice;

        string summary = minPrice == maxPrice
            ? SalesCalculationService.FormatCurrency(minPrice)
            : $"{SalesCalculationService.FormatCurrency(minPrice)} – {maxPrice:N2}";

        return (sellableTotal, summary, earliestPrice);
    }

    /// <summary>
    /// Computes an exact non-mutating FEFO batch allocation and LKR line total for a cart medicine.
    /// Throws <see cref="InvalidOperationException"/> if requested quantity exceeds live unexpired sellable stock.
    /// </summary>
    public async Task<(SaleLineCalculationResult LineResult, int LiveSellableStock)> PreviewCartLineAsync(
        uint medicineId,
        int requestedQuantity,
        decimal itemDiscountAmount = 0m,
        CancellationToken cancellationToken = default)
    {
        if (medicineId == 0)
        {
            throw new InvalidOperationException("Select a valid active medicine.");
        }

        if (requestedQuantity <= 0)
        {
            throw new InvalidOperationException("Quantity must be a positive whole number greater than zero.");
        }

        IReadOnlyList<BatchInventoryItem> eligibleBatches = await _inventoryStockService
            .GetSellableBatchesFefoAsync(medicineId, cancellationToken)
            .ConfigureAwait(false);

        int liveSellable = eligibleBatches.Sum(b => b.AvailableQuantity);
        if (liveSellable <= 0)
        {
            throw new InvalidOperationException("This medicine currently has no unexpired sellable stock available.");
        }

        if (requestedQuantity > liveSellable)
        {
            throw new InvalidOperationException(
                $"Requested quantity ({requestedQuantity}) exceeds available sellable stock ({liveSellable}).");
        }

        IReadOnlyList<FefoBatchAllocation> slices = await _inventoryStockService
            .PlanFefoAllocationAsync(medicineId, requestedQuantity, cancellationToken)
            .ConfigureAwait(false);

        SaleLineCalculationResult lineResult = _calculationService.CalculateLineFromFefoSlices(slices, itemDiscountAmount);
        return (lineResult, liveSellable);
    }

    public SaleTotalsCalculationResult CalculateCartTotals(
        IEnumerable<SaleLineCalculationResult> lines,
        decimal invoiceDiscountAmount = 0m)
    {
        return _calculationService.CalculateInvoiceTotals(lines, invoiceDiscountAmount);
    }
}
