using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Exception carrying structured field validation errors for sales checkout or void requests.
/// </summary>
public sealed class SaleValidationException : InvalidOperationException
{
    public SaleValidationException(
        string message,
        SalesValidationResult validationResult,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ValidationResult = validationResult ?? SalesValidationResult.Valid;
    }

    public SalesValidationResult ValidationResult { get; }
}

/// <summary>
/// Thrown when locked FEFO batch stock or batch selling prices changed between the POS cart preview
/// and authoritative checkout deduction. The transaction is rolled back and the operator must review
/// the refreshed cart before proceeding.
/// </summary>
public sealed class SalePriceOrAllocationChangedException : InvalidOperationException
{
    public SalePriceOrAllocationChangedException(
        decimal expectedTotalLkr,
        decimal authoritativeTotalLkr,
        string message)
        : base(message)
    {
        ExpectedTotalLkr = expectedTotalLkr;
        AuthoritativeTotalLkr = authoritativeTotalLkr;
    }

    public decimal ExpectedTotalLkr { get; }

    public decimal AuthoritativeTotalLkr { get; }
}

/// <summary>
/// Thrown when a database transport or timeout error occurs during transaction commit and
/// post-commit verification cannot determine whether the sale committed.
/// Retains the submission <see cref="InvoiceNumber"/> so the operator can verify status safely
/// without creating duplicate sales or stock deductions.
/// </summary>
public sealed class SaleCommitOutcomeUncertainException : InvalidOperationException
{
    public SaleCommitOutcomeUncertainException(
        string invoiceNumber,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        InvoiceNumber = invoiceNumber;
    }

    public string InvoiceNumber { get; }
}
