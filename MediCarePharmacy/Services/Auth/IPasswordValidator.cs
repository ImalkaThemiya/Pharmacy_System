namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Validates password creation and password change inputs against security rules.
/// Not applied during login verification so existing credentials remain verifiable.
/// </summary>
public interface IPasswordValidator
{
    PasswordValidationResult ValidateNewPassword(
        string? password,
        string? username = null);

    PasswordValidationResult ValidatePasswordWithConfirmation(
        string? password,
        string? confirmPassword,
        string? username = null);
}
