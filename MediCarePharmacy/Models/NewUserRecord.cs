namespace MediCarePharmacy.Models;

/// <summary>
/// Internal payload used by authorized services when creating a new user row with an already-hashed password.
/// </summary>
internal sealed class NewUserRecord
{
    public required uint RoleId { get; init; }

    public required string Username { get; init; }

    public required string PasswordHash { get; init; }

    public required string FullName { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public bool IsActive { get; init; } = true;
}
