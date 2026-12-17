namespace MediCarePharmacy.Models;

/// <summary>
/// Internal classification of authentication failure outcomes.
/// </summary>
public enum AuthenticationFailureReason
{
    None = 0,
    InvalidInput = 1,
    InvalidCredentials = 2,
    InactiveAccount = 3,
    InactiveRole = 4,
    RateLimited = 5,
    ServiceUnavailable = 6
}

/// <summary>
/// Credential-free outcome returned by the authentication service.
/// Never exposes plaintext passwords or password hashes.
/// </summary>
public sealed class AuthenticationResult
{
    private AuthenticationResult(
        bool isSuccess,
        string message,
        User? user,
        AuthenticationFailureReason failureReason)
    {
        IsSuccess = isSuccess;
        Message = message;
        User = user;
        FailureReason = failureReason;
    }

    public bool IsSuccess { get; }

    public string Message { get; }

    public User? User { get; }

    public AuthenticationFailureReason FailureReason { get; }

    public static AuthenticationResult Succeeded(
        User user,
        string message = "Authentication succeeded.")
    {
        ArgumentNullException.ThrowIfNull(user);
        return new AuthenticationResult(true, message, user, AuthenticationFailureReason.None);
    }

    public static AuthenticationResult Failed(
        AuthenticationFailureReason failureReason,
        string message)
    {
        if (failureReason == AuthenticationFailureReason.None)
        {
            throw new ArgumentException("A failure result must specify a failure reason.", nameof(failureReason));
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("Failure message cannot be empty.", nameof(message));
        }

        return new AuthenticationResult(false, message, null, failureReason);
    }
}
