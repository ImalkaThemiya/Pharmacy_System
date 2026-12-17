namespace MediCarePharmacy.Models;

/// <summary>
/// Permitted profile, username, role assignment, and status fields when updating an existing user account.
/// Intentionally excludes <c>password_hash</c>.
/// </summary>
public sealed class UpdateUserDetailsRequest
{
    public required uint UserId { get; init; }

    public required uint RoleId { get; init; }

    public required string Username { get; init; }

    public required string FullName { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public bool IsActive { get; init; } = true;
}
