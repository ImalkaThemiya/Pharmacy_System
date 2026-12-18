using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Thrown by <see cref="PurchaseService"/> when authoritative server-side purchase
/// validation fails before opening a database transaction.
/// </summary>
public sealed class PurchaseValidationException : InvalidOperationException
{
    public PurchaseValidationException(PurchaseValidationResult validationResult)
        : base(string.IsNullOrWhiteSpace(validationResult?.ErrorSummary)
            ? "One or more purchase fields are invalid. Please review the form and try again."
            : validationResult.ErrorSummary)
    {
        ValidationResult = validationResult ?? throw new ArgumentNullException(nameof(validationResult));
    }

    public PurchaseValidationResult ValidationResult { get; }
}

/// <summary>
/// Thrown when a database failure occurs during transaction commit and subsequent
/// verification cannot confirm whether the purchase was committed or rolled back.
/// Preserves the original <see cref="PurchaseNumber"/> so the caller can reconcile status
/// instead of blindly resubmitting under a new purchase number.
/// </summary>
public sealed class PurchaseCommitOutcomeUncertainException : InvalidOperationException
{
    public PurchaseCommitOutcomeUncertainException(
        string purchaseNumber,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        PurchaseNumber = purchaseNumber ?? throw new ArgumentNullException(nameof(purchaseNumber));
    }

    public string PurchaseNumber { get; }
}
