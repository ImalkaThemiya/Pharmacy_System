using System.Net.Mail;
using System.Text.RegularExpressions;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Shared schema-aligned input validation helpers for user account creation and updates.
/// </summary>
internal static partial class UserInputValidator
{
    public const int MaxFullNameLength = 120;
    public const int MinUsernameLength = 3;
    public const int MaxUsernameLength = 50;
    public const int MaxEmailLength = 150;
    public const int MaxPhoneLength = 25;

    public static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static void ValidateProfileFields(
        string? fullName,
        string? username,
        string? email,
        string? phone,
        IDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        string trimmedFullName = fullName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedFullName))
        {
            errors["FullName"] = "Full name is required.";
        }
        else if (trimmedFullName.Length > MaxFullNameLength)
        {
            errors["FullName"] = $"Full name must not exceed {MaxFullNameLength} characters.";
        }

        string trimmedUsername = username?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedUsername))
        {
            errors["Username"] = "Username is required.";
        }
        else if (trimmedUsername.Length < MinUsernameLength || trimmedUsername.Length > MaxUsernameLength)
        {
            errors["Username"] = $"Username must be between {MinUsernameLength} and {MaxUsernameLength} characters.";
        }
        else if (!UsernamePattern().IsMatch(trimmedUsername))
        {
            errors["Username"] =
                "Username must start with a letter or digit and contain only letters, digits, '.', '_', or '-'.";
        }

        string? trimmedEmail = NormalizeOptional(email);
        if (trimmedEmail is not null)
        {
            if (trimmedEmail.Length > MaxEmailLength)
            {
                errors["Email"] = $"Email address must not exceed {MaxEmailLength} characters.";
            }
            else if (!IsValidEmail(trimmedEmail))
            {
                errors["Email"] = "Enter a valid email address.";
            }
        }

        string? trimmedPhone = NormalizeOptional(phone);
        if (trimmedPhone is not null)
        {
            if (trimmedPhone.Length > MaxPhoneLength)
            {
                errors["Phone"] = $"Phone number must not exceed {MaxPhoneLength} characters.";
            }
            else if (!IsValidPhone(trimmedPhone))
            {
                errors["Phone"] =
                    "Phone number must contain 7 to 25 valid phone characters (digits, spaces, +, -, parentheses).";
            }
        }
    }

    public static bool IsValidEmail(string email)
    {
        if (email.Any(char.IsWhiteSpace))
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
        return domainPart.Contains('.') && !domainPart.StartsWith('.') && !domainPart.EndsWith('.');
    }

    public static bool IsValidPhone(string phone)
    {
        if (!PhoneAllowedCharsPattern().IsMatch(phone))
        {
            return false;
        }

        return phone.Count(char.IsDigit) >= 7;
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{2,49}$")]
    private static partial Regex UsernamePattern();

    [GeneratedRegex("^[0-9+\\-()\\s]+$")]
    private static partial Regex PhoneAllowedCharsPattern();
}
