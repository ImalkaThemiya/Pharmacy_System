using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Exception carrying field-level validation errors for customer create/update workflows.
/// </summary>
public sealed class CustomerValidationException : InvalidOperationException
{
    public CustomerValidationException(
        string message,
        IReadOnlyDictionary<string, string> fieldErrors,
        Exception? innerException = null)
        : base(message, innerException)
    {
        FieldErrors = fieldErrors ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, string> FieldErrors { get; }
}
