namespace MediCarePharmacy.Models;

/// <summary>
/// Permitted personal profile fields editable by the signed-in user.
/// Intentionally excludes <c>UserId</c>, <c>Username</c>, <c>RoleId</c>, and <c>IsActive</c>.
/// </summary>
public sealed class UpdateOwnProfileRequest
{
    public string FullName { get; init; } = string.Empty;

    public string? Email { get; init; }

    public string? Phone { get; init; }
}

/// <summary>
/// Input model for self-service password change.
/// </summary>
public sealed class ChangePasswordRequest
{
    public string CurrentPassword { get; init; } = string.Empty;

    public string NewPassword { get; init; } = string.Empty;

    public string ConfirmNewPassword { get; init; } = string.Empty;
}

/// <summary>
/// Input model for Administrator password reset of another user account.
/// </summary>
public sealed class AdminResetPasswordRequest
{
    public uint TargetUserId { get; init; }

    public string TargetUsername { get; init; } = string.Empty;

    public string AdministratorCurrentPassword { get; init; } = string.Empty;

    public string NewPassword { get; init; } = string.Empty;

    public string ConfirmNewPassword { get; init; } = string.Empty;
}

/// <summary>
/// Failure classifications for profile and password operations.
/// </summary>
public enum PasswordOperationFailureReason
{
    None = 0,
    Unauthorized = 1,
    ValidationFailed = 2,
    InvalidCurrentPassword = 3,
    PasswordReused = 4,
    ConcurrentModification = 5,
    NotFound = 6,
    InactiveAccount = 7,
    SelfResetNotAllowed = 8,
    DatabaseUnavailable = 9,
    UnexpectedError = 10
}

/// <summary>
/// Credential-free result returned for password change and administrator reset operations.
/// </summary>
public sealed class PasswordOperationResult
{
    private PasswordOperationResult(
        bool isSuccess,
        string message,
        bool requiresReauthentication,
        PasswordOperationFailureReason failureReason,
        IReadOnlyDictionary<string, string> fieldErrors)
    {
        IsSuccess = isSuccess;
        Message = message;
        RequiresReauthentication = requiresReauthentication;
        FailureReason = failureReason;
        FieldErrors = fieldErrors;
    }

    public bool IsSuccess { get; }

    public string Message { get; }

    public bool RequiresReauthentication { get; }

    public PasswordOperationFailureReason FailureReason { get; }

    public IReadOnlyDictionary<string, string> FieldErrors { get; }

    public static PasswordOperationResult Succeeded(
        string message,
        bool requiresReauthentication = false) =>
        new(true, message, requiresReauthentication, PasswordOperationFailureReason.None, new Dictionary<string, string>());

    public static PasswordOperationResult Failed(
        PasswordOperationFailureReason failureReason,
        string message,
        IReadOnlyDictionary<string, string>? fieldErrors = null)
    {
        if (failureReason == PasswordOperationFailureReason.None)
        {
            throw new ArgumentException("Failure reason cannot be None.", nameof(failureReason));
        }

        return new PasswordOperationResult(
            false,
            message,
            false,
            failureReason,
            fieldErrors ?? new Dictionary<string, string>());
    }
}
