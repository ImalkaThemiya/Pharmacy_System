namespace MediCarePharmacy.Models;

/// <summary>
/// Safe user domain model for UI bindings, user administration lists, profiles, and session state.
/// Intentionally excludes <c>password_hash</c> so sensitive credentials are never exposed outside authentication.
/// </summary>
public sealed class User
{
    public uint UserId { get; init; }

    public uint RoleId { get; init; }

    public string RoleName { get; init; } = string.Empty;

    public bool IsRoleActive { get; init; } = true;

    public string Username { get; init; } = string.Empty;

    public string FullName { get; init; } = string.Empty;

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public bool IsActive { get; init; } = true;

    public DateTime? LastLoginAt { get; init; }

    public DateTime CreatedAt { get; init; }

    public DateTime UpdatedAt { get; init; }
}
