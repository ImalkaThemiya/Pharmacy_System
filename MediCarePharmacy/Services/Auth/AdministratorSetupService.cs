using System.Net.Mail;
using System.Text.RegularExpressions;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Implements startup initialization checks and atomic first-time Administrator provisioning.
/// Locks the active <c>Administrator</c> role row inside a MySQL transaction and rechecks
/// whether <c>users</c> is empty before creating the single initial administrator account.
/// </summary>
public sealed partial class AdministratorSetupService : IAdministratorSetupService
{
    public const int MaxFullNameLength = 120;
    public const int MinUsernameLength = 3;
    public const int MaxUsernameLength = 50;
    public const int MaxEmailLength = 150;
    public const int MaxPhoneLength = 25;

    private readonly IProvisioningStore _provisioningStore;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IPasswordValidator _passwordValidator;

    public AdministratorSetupService()
        : this(new DatabaseConnection())
    {
    }

    public AdministratorSetupService(DatabaseConnection databaseConnection)
        : this(
            new MySqlProvisioningStore(
                databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection)),
                new AuthRepository(databaseConnection),
                new UserRepository(databaseConnection),
                new RoleRepository(databaseConnection)),
            new PasswordHasher(),
            new PasswordValidator())
    {
    }

    internal AdministratorSetupService(
        IProvisioningStore provisioningStore,
        IPasswordHasher passwordHasher,
        IPasswordValidator passwordValidator)
    {
        _provisioningStore = provisioningStore ?? throw new ArgumentNullException(nameof(provisioningStore));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _passwordValidator = passwordValidator ?? throw new ArgumentNullException(nameof(passwordValidator));
    }

    public Task<SystemInitializationCheckResult> CheckInitializationStatusAsync(
        CancellationToken cancellationToken = default)
    {
        return _provisioningStore.CheckInitializationStatusAsync(cancellationToken);
    }

    public IReadOnlyDictionary<string, string> ValidateSetupRequest(AdministratorSetupRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        string trimmedFullName = request.FullName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedFullName))
        {
            errors[nameof(AdministratorSetupRequest.FullName)] = "Full name is required.";
        }
        else if (trimmedFullName.Length > MaxFullNameLength)
        {
            errors[nameof(AdministratorSetupRequest.FullName)] =
                $"Full name must not exceed {MaxFullNameLength} characters.";
        }

        string trimmedUsername = request.Username?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedUsername))
        {
            errors[nameof(AdministratorSetupRequest.Username)] = "Username is required.";
        }
        else if (trimmedUsername.Length < MinUsernameLength || trimmedUsername.Length > MaxUsernameLength)
        {
            errors[nameof(AdministratorSetupRequest.Username)] =
                $"Username must be between {MinUsernameLength} and {MaxUsernameLength} characters.";
        }
        else if (!UsernamePattern().IsMatch(trimmedUsername))
        {
            errors[nameof(AdministratorSetupRequest.Username)] =
                "Username must start with a letter or digit and contain only letters, digits, '.', '_', or '-'.";
        }

        string? trimmedEmail = NormalizeOptional(request.Email);
        if (trimmedEmail is not null)
        {
            if (trimmedEmail.Length > MaxEmailLength)
            {
                errors[nameof(AdministratorSetupRequest.Email)] =
                    $"Email address must not exceed {MaxEmailLength} characters.";
            }
            else if (!IsValidEmail(trimmedEmail))
            {
                errors[nameof(AdministratorSetupRequest.Email)] = "Enter a valid email address.";
            }
        }

        string? trimmedPhone = NormalizeOptional(request.Phone);
        if (trimmedPhone is not null)
        {
            if (trimmedPhone.Length > MaxPhoneLength)
            {
                errors[nameof(AdministratorSetupRequest.Phone)] =
                    $"Phone number must not exceed {MaxPhoneLength} characters.";
            }
            else if (!IsValidPhone(trimmedPhone))
            {
                errors[nameof(AdministratorSetupRequest.Phone)] =
                    "Phone number must contain 7 to 25 valid phone characters (digits, spaces, +, -, parentheses).";
            }
        }

        PasswordValidationResult passwordValidation = _passwordValidator.ValidatePasswordWithConfirmation(
            request.Password,
            request.ConfirmPassword,
            trimmedUsername);

        if (!passwordValidation.IsValid)
        {
            List<string> passwordErrors = [];
            string? confirmError = null;

            foreach (string err in passwordValidation.Errors)
            {
                if (err.Contains("confirmation", StringComparison.OrdinalIgnoreCase))
                {
                    confirmError = err;
                }
                else
                {
                    passwordErrors.Add(err);
                }
            }

            if (passwordErrors.Count > 0)
            {
                errors[nameof(AdministratorSetupRequest.Password)] = string.Join(" ", passwordErrors);
            }

            if (confirmError is not null)
            {
                errors[nameof(AdministratorSetupRequest.ConfirmPassword)] = confirmError;
            }
        }

        return errors;
    }

    public async Task<AdministratorSetupResult> ProvisionFirstAdministratorAsync(
        AdministratorSetupRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyDictionary<string, string> fieldErrors = ValidateSetupRequest(request);
        if (fieldErrors.Count > 0)
        {
            return AdministratorSetupResult.Failed(
                SetupFailureReason.ValidationFailed,
                "Please correct the highlighted fields before creating the Administrator account.",
                fieldErrors);
        }

        string normalizedFullName = request.FullName.Trim();
        string normalizedUsername = request.Username.Trim();
        string? normalizedEmail = NormalizeOptional(request.Email);
        string? normalizedPhone = NormalizeOptional(request.Phone);

        return await _provisioningStore.ExecuteAtomicProvisioningAsync(async scope =>
        {
            // Lock the Administrator role row first so concurrent setup requests serialize
            // even when the users table is empty.
            Role? adminRole = await scope
                .LockAdministratorRoleAsync(cancellationToken)
                .ConfigureAwait(false);

            if (adminRole is null)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return AdministratorSetupResult.Failed(
                    SetupFailureReason.MissingOrInactiveAdministratorRole,
                    "The required 'Administrator' role does not exist. Seed the roles table before creating the initial administrator.");
            }

            if (!adminRole.IsActive)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return AdministratorSetupResult.Failed(
                    SetupFailureReason.MissingOrInactiveAdministratorRole,
                    "The 'Administrator' role is currently inactive and cannot be assigned.");
            }

            bool anyUsersExist = await scope
                .AnyUsersExistAsync(cancellationToken)
                .ConfigureAwait(false);

            if (anyUsersExist)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return AdministratorSetupResult.Failed(
                    SetupFailureReason.AlreadyInitialized,
                    "An existing user account was already detected. First-time administrator setup can only run when no user accounts exist.");
            }

            string passwordHash = _passwordHasher.HashPassword(request.Password);
            NewUserRecord newAdmin = new()
            {
                RoleId = adminRole.RoleId,
                Username = normalizedUsername,
                PasswordHash = passwordHash,
                FullName = normalizedFullName,
                Email = normalizedEmail,
                Phone = normalizedPhone,
                IsActive = true
            };

            uint createdUserId = await scope
                .CreateAdministratorAsync(newAdmin, cancellationToken)
                .ConfigureAwait(false);

            if (createdUserId == 0)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return AdministratorSetupResult.Failed(
                    SetupFailureReason.VerificationFailed,
                    "The Administrator account could not be verified after insertion. Changes were rolled back.");
            }

            User? verifiedUser = await scope
                .GetUserByIdAsync(createdUserId, cancellationToken)
                .ConfigureAwait(false);

            if (verifiedUser is null
                || verifiedUser.RoleId != adminRole.RoleId
                || !string.Equals(verifiedUser.RoleName, SystemRoleNames.Administrator, StringComparison.Ordinal)
                || !verifiedUser.IsActive)
            {
                await scope.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return AdministratorSetupResult.Failed(
                    SetupFailureReason.VerificationFailed,
                    "Administrator account verification failed inside the transaction. Changes were rolled back.");
            }

            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);

            return AdministratorSetupResult.Succeeded(
                verifiedUser,
                $"Initial Administrator account '{verifiedUser.Username}' created successfully.");
        }, cancellationToken).ConfigureAwait(false);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsValidEmail(string email)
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

    private static bool IsValidPhone(string phone)
    {
        if (!PhoneAllowedCharsPattern().IsMatch(phone))
        {
            return false;
        }

        int digitCount = phone.Count(char.IsDigit);
        return digitCount >= 7;
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{2,49}$")]
    private static partial Regex UsernamePattern();

    [GeneratedRegex("^[0-9+\\-()\\s]+$")]
    private static partial Regex PhoneAllowedCharsPattern();
}
