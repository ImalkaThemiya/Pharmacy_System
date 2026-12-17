namespace MediCarePharmacy.Models;

/// <summary>
/// Represents a row in the <c>roles</c> table.
/// </summary>
public sealed class Role
{
    public uint RoleId { get; init; }

    public string RoleName { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public bool IsActive { get; init; } = true;

    public DateTime CreatedAt { get; init; }

    public DateTime UpdatedAt { get; init; }
}
