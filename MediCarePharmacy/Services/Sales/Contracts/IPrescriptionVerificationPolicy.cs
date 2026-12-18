using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Context evaluated when one or more medicines in a POS cart have <c>medicines.requires_prescription = 1</c>.
/// </summary>
public sealed record PrescriptionVerificationContext(
    SystemRole OperatorRole,
    uint OperatorUserId,
    IReadOnlyList<uint> PrescriptionMedicineIds,
    string? VerificationReference);

/// <summary>
/// Result of evaluating whether prescription-required medicines may proceed to checkout.
/// </summary>
public sealed record PrescriptionVerificationResult(
    bool IsApproved,
    string? DenialMessage = null)
{
    public static PrescriptionVerificationResult Approved() => new(true, null);

    public static PrescriptionVerificationResult Denied(string denialMessage) =>
        new(false, denialMessage);
}

/// <summary>
/// Integration point for the team-approved prescription verification workflow required whenever
/// a POS sale includes medicines marked <c>requires_prescription = 1</c>.
/// </summary>
public interface IPrescriptionVerificationPolicy
{
    bool IsWorkflowApproved { get; }

    Task<PrescriptionVerificationResult> VerifyAsync(
        PrescriptionVerificationContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default fail-closed prescription policy used until the team defines and approves a clinical
/// prescription verification workflow. Prevents checkout of prescription-required medicines
/// rather than treating an unverified cashier checkbox as sufficient authorization.
/// </summary>
public sealed class DefaultDenyPrescriptionVerificationPolicy : IPrescriptionVerificationPolicy
{
    public const string DefaultDenialMessage =
        "Checkout of prescription-required (Rx) medicines is currently blocked because no approved prescription verification workflow has been configured. " +
        "Remove Rx items or complete team approval for prescription verification before dispensing.";

    public bool IsWorkflowApproved => false;

    public Task<PrescriptionVerificationResult> VerifyAsync(
        PrescriptionVerificationContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.PrescriptionMedicineIds.Count == 0)
        {
            return Task.FromResult(PrescriptionVerificationResult.Approved());
        }

        return Task.FromResult(PrescriptionVerificationResult.Denied(DefaultDenialMessage));
    }
}
