using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Policy decision returned when evaluating whether physical stock from a voided sale
/// may be restored into sellable <c>medicine_batches</c> via <c>RETURN_IN</c>.
/// </summary>
public sealed record SaleVoidReturnPolicyResult(
    bool IsStockReturnAllowed,
    string? DenialMessage = null)
{
    public static SaleVoidReturnPolicyResult Allowed() => new(true, null);

    public static SaleVoidReturnPolicyResult Denied(string message) => new(false, message);
}

/// <summary>
/// Policy contract governing whether dispensed medicines from a voided sale may be returned
/// to sellable inventory. Dispensed, damaged, expired, or unverified medicines must NEVER
/// be automatically restored to sellable stock.
/// </summary>
public interface ISaleVoidReturnPolicy
{
    /// <summary>
    /// True only when an approved physical-stock return &amp; inspection policy is enabled.
    /// </summary>
    bool IsStockReturnPolicyApproved { get; }

    SaleVoidReturnPolicyResult EvaluateStockReturn(
        SaleDetailsDto saleDetails,
        SaleVoidRequest request);
}

/// <summary>
/// Default fail-closed return policy: allows Administrator-authorized financial voiding and
/// internal refund recording (<see cref="SaleVoidRequest.RestoreVerifiedStockToInventory"/> = <c>false</c>),
/// while blocking automatic restocking of dispensed medicines (<c>RETURN_IN</c>) until a formal
/// pharmacy physical-return inspection policy is approved.
/// </summary>
public sealed class DefaultSupervisedSaleVoidReturnPolicy : ISaleVoidReturnPolicy
{
    public const string StockReturnBlockedMessage =
        "Returning dispensed medicines to sellable inventory is currently disabled because no approved physical-return inspection policy is configured. " +
        "You may still record the financial void and refund without restocking, or enable an approved return policy.";

    public bool IsStockReturnPolicyApproved => false;

    public SaleVoidReturnPolicyResult EvaluateStockReturn(
        SaleDetailsDto saleDetails,
        SaleVoidRequest request)
    {
        ArgumentNullException.ThrowIfNull(saleDetails);
        ArgumentNullException.ThrowIfNull(request);

        if (!request.RestoreVerifiedStockToInventory)
        {
            return SaleVoidReturnPolicyResult.Allowed();
        }

        return SaleVoidReturnPolicyResult.Denied(StockReturnBlockedMessage);
    }
}
