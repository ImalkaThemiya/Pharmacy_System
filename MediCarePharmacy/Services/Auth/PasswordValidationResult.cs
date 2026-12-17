namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Represents the outcome of validating a newly created or updated password.
/// Never contains the candidate password text.
/// </summary>
public sealed class PasswordValidationResult
{
    private PasswordValidationResult(bool isValid, IReadOnlyList<string> errors)
    {
        IsValid = isValid;
        Errors = errors;
    }

    public bool IsValid { get; }

    public IReadOnlyList<string> Errors { get; }

    public string ErrorMessage => Errors.Count == 0
        ? string.Empty
        : string.Join(Environment.NewLine, Errors);

    public static PasswordValidationResult Success() =>
        new(true, Array.Empty<string>());

    public static PasswordValidationResult Failure(IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (errors.Count == 0)
        {
            throw new ArgumentException("At least one validation error is required.", nameof(errors));
        }

        return new PasswordValidationResult(false, errors);
    }
}
