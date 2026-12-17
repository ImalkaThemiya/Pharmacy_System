namespace MediCarePharmacy.Models;

/// <summary>
/// Summary counts computed across all persisted staff accounts.
/// </summary>
public sealed record UserSummaryStatistics(
    int TotalUsers,
    int ActiveUsers,
    int InactiveUsers,
    int AdministratorCount);

/// <summary>
/// Input model for creating a new staff account from the User Management module.
/// </summary>
public sealed class CreateUserRequest
{
    public string FullName { get; init; } = string.Empty;

    public string Username { get; init; } = string.Empty;

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public uint RoleId { get; init; }

    public string Password { get; init; } = string.Empty;

    public string ConfirmPassword { get; init; } = string.Empty;

    public bool IsActive { get; init; } = true;
}

/// <summary>
/// Input model for editing permitted details of an existing user account (excluding passwords).
/// </summary>
public sealed class EditUserRequest
{
    public uint UserId { get; init; }

    public string FullName { get; init; } = string.Empty;

    public string Username { get; init; } = string.Empty;

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public uint RoleId { get; init; }

    public bool IsActive { get; init; } = true;
}

/// <summary>
/// Classifications for user administration failures.
/// </summary>
public enum UserOperationFailureReason
{
    None = 0,
    Unauthorized = 1,
    ValidationFailed = 2,
    DuplicateUsername = 3,
    DuplicateEmail = 4,
    NotFound = 5,
    InvalidOrInactiveRole = 6,
    SelfActionForbidden = 7,
    LastAdministratorProtected = 8,
    DatabaseUnavailable = 9,
    UnexpectedError = 10
}

/// <summary>
/// Credential-free result for user creation, edit, or status-change operations.
/// </summary>
public sealed class UserOperationResult
{
    private UserOperationResult(
        bool isSuccess,
        string message,
        User? user,
        UserOperationFailureReason failureReason,
        IReadOnlyDictionary<string, string> fieldErrors)
    {
        IsSuccess = isSuccess;
        Message = message;
        User = user;
        FailureReason = failureReason;
        FieldErrors = fieldErrors;
    }

    public bool IsSuccess { get; }

    public string Message { get; }

    public User? User { get; }

    public UserOperationFailureReason FailureReason { get; }

    public IReadOnlyDictionary<string, string> FieldErrors { get; }

    public static UserOperationResult Succeeded(User user, string message)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new UserOperationResult(true, message, user, UserOperationFailureReason.None, new Dictionary<string, string>());
    }

    public static UserOperationResult Failed(
        UserOperationFailureReason failureReason,
        string message,
        IReadOnlyDictionary<string, string>? fieldErrors = null)
    {
        if (failureReason == UserOperationFailureReason.None)
        {
            throw new ArgumentException("Failure reason cannot be None.", nameof(failureReason));
        }

        return new UserOperationResult(
            false,
            message,
            null,
            failureReason,
            fieldErrors ?? new Dictionary<string, string>());
    }
}

/// <summary>
/// Credential-free query result containing filtered user rows and overall summary statistics.
/// </summary>
public sealed class UserListResult
{
    private UserListResult(
        bool isSuccess,
        string message,
        IReadOnlyList<User> users,
        UserSummaryStatistics summary,
        UserOperationFailureReason failureReason)
    {
        IsSuccess = isSuccess;
        Message = message;
        Users = users;
        Summary = summary;
        FailureReason = failureReason;
    }

    public bool IsSuccess { get; }

    public string Message { get; }

    public IReadOnlyList<User> Users { get; }

    public UserSummaryStatistics Summary { get; }

    public UserOperationFailureReason FailureReason { get; }

    public static UserListResult Succeeded(IReadOnlyList<User> users, UserSummaryStatistics summary) =>
        new(true, string.Empty, users, summary, UserOperationFailureReason.None);

    public static UserListResult Failed(UserOperationFailureReason reason, string message) =>
        new(false, message, Array.Empty<User>(), new UserSummaryStatistics(0, 0, 0, 0), reason);
}
