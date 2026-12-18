using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Decision returned by <see cref="ICashierDiscountPolicy"/> when evaluating whether an operator role
/// is authorized to apply a requested discount amount.
/// </summary>
public sealed record DiscountAuthorizationResult(
    bool IsAllowed,
    string? ErrorMessage = null,
    decimal? MaxAllowedDiscountLkr = null)
{
    public static DiscountAuthorizationResult Allowed(decimal? maxAllowedDiscountLkr = null) =>
        new(true, null, maxAllowedDiscountLkr);

    public static DiscountAuthorizationResult Denied(string errorMessage, decimal? maxAllowedDiscountLkr = null) =>
        new(false, errorMessage, maxAllowedDiscountLkr);
}

/// <summary>
/// Policy contract governing role-based discount caps referenced in <c>Database/BusinessRules.md</c>.
/// Because <see cref="ApplicationSettings"/> does not yet define an approved cashier discount percentage cap,
/// this contract allows plugging in a team-approved cap later without modifying calculation or UI callers.
/// </summary>
public interface ICashierDiscountPolicy
{
    /// <summary>
    /// Indicates whether an approved discretionary discount cap has been configured for the Cashier role.
    /// </summary>
    bool IsCashierDiscountCapConfigured { get; }

    /// <summary>
    /// Evaluates whether <paramref name="role"/> may apply <paramref name="requestedDiscountLkr"/>
    /// against <paramref name="eligibleBaseAmountLkr"/>.
    /// </summary>
    DiscountAuthorizationResult EvaluateDiscount(
        SystemRole role,
        decimal requestedDiscountLkr,
        decimal eligibleBaseAmountLkr);
}

/// <summary>
/// Default fail-closed discount policy used until the team approves and configures a cashier discount cap.
/// Denies discretionary non-zero discounts for <see cref="SystemRole.Cashier"/> rather than allowing
/// unrestricted discounts, while permitting valid discounts (up to the eligible base amount) for
/// <see cref="SystemRole.Administrator"/> and <see cref="SystemRole.Pharmacist"/>.
/// </summary>
public sealed class DefaultRestrictedCashierDiscountPolicy : ICashierDiscountPolicy
{
    public const string CashierDiscountBlockedMessage =
        "Discretionary discounts for Cashiers are currently disabled because no approved cashier discount limit has been configured. " +
        "Set discount to LKR 0.00 or request Administrator/Pharmacist approval.";

    public bool IsCashierDiscountCapConfigured => false;

    public DiscountAuthorizationResult EvaluateDiscount(
        SystemRole role,
        decimal requestedDiscountLkr,
        decimal eligibleBaseAmountLkr)
    {
        if (requestedDiscountLkr < 0m)
        {
            return DiscountAuthorizationResult.Denied("Discount amount cannot be negative.");
        }

        if (requestedDiscountLkr > eligibleBaseAmountLkr)
        {
            return DiscountAuthorizationResult.Denied(
                "Discount amount cannot exceed the eligible item or invoice amount.",
                eligibleBaseAmountLkr);
        }

        if (role == SystemRole.Cashier && requestedDiscountLkr > 0m)
        {
            return DiscountAuthorizationResult.Denied(CashierDiscountBlockedMessage, 0m);
        }

        if (role is SystemRole.Administrator or SystemRole.Pharmacist)
        {
            return DiscountAuthorizationResult.Allowed(eligibleBaseAmountLkr);
        }

        // Unknown / unrecognized roles fail closed on any non-zero discount.
        return requestedDiscountLkr == 0m
            ? DiscountAuthorizationResult.Allowed(0m)
            : DiscountAuthorizationResult.Denied("Your role is not authorized to apply discretionary discounts.", 0m);
    }
}
