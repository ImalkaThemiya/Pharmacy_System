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
public sealed class AdministratorSetupService : IAdministratorSetupService
{
    public const int MaxFullNameLength = UserInputValidator.MaxFullNameLength;
    public const int MinUsernameLength = UserInputValidator.MinUsernameLength;
    public const int MaxUsernameLength = UserInputValidator.MaxUsernameLength;
    public const int MaxEmailLength = UserInputValidator.MaxEmailLength;
    public const int MaxPhoneLength = UserInputValidator.MaxPhoneLength;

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
        UserInputValidator.ValidateProfileFields(
            request.FullName,
            request.Username,
            request.Email,
            request.Phone,
            errors);

        string trimmedUsername = request.Username?.Trim() ?? string.Empty;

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
        string? normalizedEmail = UserInputValidator.NormalizeOptional(request.Email);
        string? normalizedPhone = UserInputValidator.NormalizeOptional(request.Phone);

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

}
