namespace MediCarePharmacy.Models;

/// <summary>
/// High-level startup state of the MediCarePharmacy database and user initialization.
/// </summary>
public enum SystemInitializationStatus
{
    DatabaseUnavailable = 0,
    SchemaMissing = 1,
    AdministratorRoleMissingOrInactive = 2,
    SetupRequired = 3,
    AlreadyInitialized = 4
}

/// <summary>
/// Result of checking whether first-time Administrator setup is required on startup.
/// </summary>
public sealed class SystemInitializationCheckResult
{
    public SystemInitializationCheckResult(SystemInitializationStatus status, string message)
    {
        Status = status;
        Message = message;
    }

    public SystemInitializationStatus Status { get; }

    public string Message { get; }

    public bool RequiresSetup => Status == SystemInitializationStatus.SetupRequired;
}

/// <summary>
/// Failure classifications for first-time Administrator provisioning.
/// </summary>
public enum SetupFailureReason
{
    None = 0,
    ValidationFailed = 1,
    AlreadyInitialized = 2,
    MissingOrInactiveAdministratorRole = 3,
    DatabaseUnavailable = 4,
    SchemaMissing = 5,
    VerificationFailed = 6,
    UnexpectedError = 7
}

/// <summary>
/// Credential-free result of attempting to provision the initial Administrator account.
/// </summary>
public sealed class AdministratorSetupResult
{
    private AdministratorSetupResult(
        bool isSuccess,
        string message,
        User? createdUser,
        SetupFailureReason failureReason,
        IReadOnlyDictionary<string, string> fieldErrors)
    {
        IsSuccess = isSuccess;
        Message = message;
        CreatedUser = createdUser;
        FailureReason = failureReason;
        FieldErrors = fieldErrors;
    }

    public bool IsSuccess { get; }

    public string Message { get; }

    public User? CreatedUser { get; }

    public SetupFailureReason FailureReason { get; }

    public IReadOnlyDictionary<string, string> FieldErrors { get; }

    public static AdministratorSetupResult Succeeded(
        User createdUser,
        string message = "Initial Administrator account created successfully.")
    {
        ArgumentNullException.ThrowIfNull(createdUser);
        return new AdministratorSetupResult(
            true,
            message,
            createdUser,
            SetupFailureReason.None,
            new Dictionary<string, string>());
    }

    public static AdministratorSetupResult Failed(
        SetupFailureReason failureReason,
        string message,
        IReadOnlyDictionary<string, string>? fieldErrors = null)
    {
        if (failureReason == SetupFailureReason.None)
        {
            throw new ArgumentException("A failure result must specify a failure reason.", nameof(failureReason));
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("Failure message cannot be empty.", nameof(message));
        }

        return new AdministratorSetupResult(
            false,
            message,
            null,
            failureReason,
            fieldErrors ?? new Dictionary<string, string>());
    }
}
