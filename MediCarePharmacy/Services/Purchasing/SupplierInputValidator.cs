using System.Net.Mail;
using System.Text.RegularExpressions;
using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Normalized supplier values produced after input validation.
/// </summary>
public sealed record NormalizedSupplierInput(
    string SupplierCode,
    string SupplierName,
    string? ContactPerson,
    string Phone,
    string? Email,
    string? Address);

/// <summary>
/// Shared schema-aligned input validation and normalization helper used by both
/// <see cref="SupplierService"/> and supplier form ViewModels.
/// </summary>
public static partial class SupplierInputValidator
{
    public const int MinPhoneDigits = 7;

    public static IReadOnlyDictionary<string, string> ValidateAndNormalize(
        string? supplierCode,
        string? supplierName,
        string? contactPerson,
        string? phone,
        string? email,
        string? address,
        out NormalizedSupplierInput normalized)
    {
        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        string code = supplierCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code))
        {
            errors[nameof(Supplier.SupplierCode)] = "Supplier code is required.";
        }
        else if (code.Length > Supplier.MaxSupplierCodeLength)
        {
            errors[nameof(Supplier.SupplierCode)] =
                $"Supplier code must not exceed {Supplier.MaxSupplierCodeLength} characters.";
        }

        string name = supplierName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            errors[nameof(Supplier.SupplierName)] = "Supplier name is required.";
        }
        else if (name.Length > Supplier.MaxSupplierNameLength)
        {
            errors[nameof(Supplier.SupplierName)] =
                $"Supplier name must not exceed {Supplier.MaxSupplierNameLength} characters.";
        }

        string? normalizedContact = NormalizeOptional(contactPerson);
        if (normalizedContact is not null && normalizedContact.Length > Supplier.MaxContactPersonLength)
        {
            errors[nameof(Supplier.ContactPerson)] =
                $"Contact person must not exceed {Supplier.MaxContactPersonLength} characters.";
        }

        string normalizedPhone = phone?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedPhone))
        {
            errors[nameof(Supplier.Phone)] = "Phone number is required.";
        }
        else if (normalizedPhone.Length > Supplier.MaxPhoneLength)
        {
            errors[nameof(Supplier.Phone)] =
                $"Phone number must not exceed {Supplier.MaxPhoneLength} characters.";
        }
        else if (!IsValidPhone(normalizedPhone))
        {
            errors[nameof(Supplier.Phone)] =
                "Enter a valid phone number (7 to 25 characters using digits, spaces, +, -, or parentheses).";
        }

        string? normalizedEmail = NormalizeOptional(email);
        if (normalizedEmail is not null)
        {
            if (normalizedEmail.Length > Supplier.MaxEmailLength)
            {
                errors[nameof(Supplier.Email)] =
                    $"Email address must not exceed {Supplier.MaxEmailLength} characters.";
            }
            else if (!IsValidEmail(normalizedEmail))
            {
                errors[nameof(Supplier.Email)] = "Enter a valid email address.";
            }
        }

        string? normalizedAddress = NormalizeOptional(address);
        if (normalizedAddress is not null && normalizedAddress.Length > Supplier.MaxAddressLength)
        {
            errors[nameof(Supplier.Address)] =
                $"Address must not exceed {Supplier.MaxAddressLength} characters.";
        }

        normalized = new NormalizedSupplierInput(
            SupplierCode: code,
            SupplierName: name,
            ContactPerson: normalizedContact,
            Phone: normalizedPhone,
            Email: normalizedEmail,
            Address: normalizedAddress);

        return errors;
    }

    public static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool IsValidPhone(string phone)
    {
        if (string.IsNullOrWhiteSpace(phone) || !PhoneAllowedCharsPattern().IsMatch(phone))
        {
            return false;
        }

        return phone.Count(char.IsDigit) >= MinPhoneDigits;
    }

    public static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (!MailAddress.TryCreate(email, out MailAddress? parsed))
        {
            return false;
        }

        int atIndex = parsed.Address.IndexOf('@');
        if (atIndex <= 0 || atIndex >= parsed.Address.Length - 1)
        {
            return false;
        }

        string domainPart = parsed.Address[(atIndex + 1)..];
        return domainPart.Contains('.')
            && !domainPart.StartsWith('.')
            && !domainPart.EndsWith('.');
    }

    [GeneratedRegex(@"^[0-9+\-()\s]+$")]
    private static partial Regex PhoneAllowedCharsPattern();
}
