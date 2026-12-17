namespace MediCarePharmacy.Models;

/// <summary>
/// Input model submitted during first-time Administrator provisioning.
/// </summary>
public sealed class AdministratorSetupRequest
{
    public string FullName { get; init; } = string.Empty;

    public string Username { get; init; } = string.Empty;

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string Password { get; init; } = string.Empty;

    public string ConfirmPassword { get; init; } = string.Empty;
}
