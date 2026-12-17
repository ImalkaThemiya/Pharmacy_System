namespace MediCarePharmacy.Models;

/// <summary>
/// Filter criteria for searching and filtering staff user accounts.
/// </summary>
public sealed class UserSearchFilter
{
    public string? SearchText { get; init; }

    public uint? RoleId { get; init; }

    public bool? IsActive { get; init; }
}
