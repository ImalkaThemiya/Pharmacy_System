namespace MediCarePharmacy.Models;

/// <summary>
/// Sensitive authentication record retrieved exclusively by the authentication service
/// to verify salted password hashes and account/role active status.
/// Never pass this type to UI ViewModels, user lists, or shared session state.
/// </summary>
internal sealed class UserAuthRecord
{
    public uint UserId { get; init; }

    public uint RoleId { get; init; }

    public string RoleName { get; init; } = string.Empty;

    public bool IsRoleActive { get; init; }

    public string Username { get; init; } = string.Empty;

    public string PasswordHash { get; init; } = string.Empty;

    public string FullName { get; init; } = string.Empty;

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public bool IsActive { get; init; }

    public DateTime? LastLoginAt { get; init; }

    public DateTime CreatedAt { get; init; }

    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Projects this authentication record to a credential-free <see cref="User"/> model.
    /// </summary>
    public User ToSafeUser() => new()
    {
        UserId = UserId,
        RoleId = RoleId,
        RoleName = RoleName,
        IsRoleActive = IsRoleActive,
        Username = Username,
        FullName = FullName,
        Email = Email,
        Phone = Phone,
        IsActive = IsActive,
        LastLoginAt = LastLoginAt,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}
