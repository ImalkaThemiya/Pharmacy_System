using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Thrown when an unauthenticated or unauthorized user attempts a protected navigation or business operation.
/// Carries only safe user-facing feedback without exposing internal details.
/// </summary>
public sealed class AuthorizationDeniedException : UnauthorizedAccessException
{
    public const string DefaultMessage = "You do not have permission to perform this action.";

    public AuthorizationDeniedException(
        string message = DefaultMessage,
        Permission? requiredPermission = null)
        : base(string.IsNullOrWhiteSpace(message) ? DefaultMessage : message)
    {
        RequiredPermission = requiredPermission;
    }

    public Permission? RequiredPermission { get; }
}
