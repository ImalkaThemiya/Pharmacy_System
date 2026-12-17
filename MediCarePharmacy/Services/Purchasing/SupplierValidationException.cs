namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Validation exception thrown by supplier business services carrying field-keyed
/// validation messages while remaining compatible with <see cref="InvalidOperationException"/> handlers.
/// </summary>
public sealed class SupplierValidationException : InvalidOperationException
{
    public SupplierValidationException(
        string message,
        IReadOnlyDictionary<string, string>? fieldErrors = null)
        : base(message)
    {
        FieldErrors = fieldErrors ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, string> FieldErrors { get; }
}
