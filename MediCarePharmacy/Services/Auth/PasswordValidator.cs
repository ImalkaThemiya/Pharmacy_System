namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Validates newly created or updated passwords:
/// minimum 12 characters, supports passphrases and special characters, allows >= 64 characters
/// without silent truncation, rejects whitespace-only and common weak passwords, and checks confirmation.
/// </summary>
public sealed class PasswordValidator : IPasswordValidator
{
    public const int MinimumLength = 12;
    public const int MaximumLength = 128;

    private static readonly HashSet<string> CommonWeakPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "123456789012",
        "1234567890123",
        "12345678901234",
        "password1234",
        "password12345",
        "password123456",
        "passw0rd1234",
        "qwertyuiopas",
        "qwerty123456",
        "admin1234567",
        "administrator",
        "administrator1",
        "letmein12345",
        "welcome12345",
        "changeme1234",
        "default12345",
        "medicare1234",
        "medicareadmin",
        "pharmacy1234",
        "pharmacyadmin",
        "iloveyou1234",
        "abc123456789",
        "000000000000",
        "111111111111",
        "aaaaaaaaaaaa"
    };

    public PasswordValidationResult ValidateNewPassword(
        string? password,
        string? username = null)
    {
        List<string> errors = ValidateCore(password, username);
        return errors.Count == 0
            ? PasswordValidationResult.Success()
            : PasswordValidationResult.Failure(errors);
    }

    public PasswordValidationResult ValidatePasswordWithConfirmation(
        string? password,
        string? confirmPassword,
        string? username = null)
    {
        List<string> errors = ValidateCore(password, username);

        if (!string.IsNullOrEmpty(password) &&
            !string.Equals(password, confirmPassword, StringComparison.Ordinal))
        {
            errors.Add("Password confirmation does not match.");
        }

        return errors.Count == 0
            ? PasswordValidationResult.Success()
            : PasswordValidationResult.Failure(errors);
    }

    private static List<string> ValidateCore(string? password, string? username)
    {
        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(password))
        {
            errors.Add("Password is required and cannot be empty or whitespace-only.");
            return errors;
        }

        if (password.Length < MinimumLength)
        {
            errors.Add($"Password must be at least {MinimumLength} characters long.");
        }

        if (password.Length > MaximumLength)
        {
            errors.Add($"Password must not exceed {MaximumLength} characters.");
        }

        if (HasOnlyRepeatedCharacters(password) || IsSequentialPattern(password))
        {
            errors.Add("Password is too predictable. Choose a stronger password or passphrase.");
        }
        else if (CommonWeakPasswords.Contains(password.Trim()))
        {
            errors.Add("This password is too common and easily guessed. Choose a stronger password or passphrase.");
        }

        if (!string.IsNullOrWhiteSpace(username))
        {
            string trimmedUsername = username.Trim();
            if (trimmedUsername.Length >= 3 &&
                string.Equals(password.Trim(), trimmedUsername, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Password cannot be the same as your username.");
            }
        }

        return errors;
    }

    private static bool HasOnlyRepeatedCharacters(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        char first = value[0];
        for (int i = 1; i < value.Length; i++)
        {
            if (value[i] != first)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSequentialPattern(string value)
    {
        if (value.Length < MinimumLength)
        {
            return false;
        }

        bool ascending = true;
        bool descending = true;

        for (int i = 1; i < value.Length; i++)
        {
            int diff = value[i] - value[i - 1];
            if (diff != 1)
            {
                ascending = false;
            }

            if (diff != -1)
            {
                descending = false;
            }

            if (!ascending && !descending)
            {
                return false;
            }
        }

        return ascending || descending;
    }
}
