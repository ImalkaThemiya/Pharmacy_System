namespace MediCarePharmacy.Services.Inventory.Contracts;

/// <summary>
/// Authorization contract consumed by Member 02 services and ViewModels.
/// Allows Member 1's authentication/session layer to supply the active authenticated user
/// and role without coupling Member 02 to Member 1's internal implementation.
/// </summary>
public interface IInventoryAuthorizationProvider
{
    bool IsAuthenticated { get; }

    uint? CurrentUserId { get; }

    string? CurrentRoleName { get; }

    /// <summary>
    /// True only when an authenticated user holds Administrator or Pharmacist permissions.
    /// </summary>
    bool CanManageMedicines { get; }

    /// <summary>
    /// Explains why restricted write operations are currently denied.
    /// </summary>
    string AccessDeniedMessage { get; }
}

/// <summary>
/// Default fail-closed authorization provider used when authentication has not been wired yet.
/// Denies restricted write operations instead of assuming Administrator privileges.
/// </summary>
public sealed class DefaultDenyInventoryAuthorizationProvider : IInventoryAuthorizationProvider
{
    public bool IsAuthenticated => false;

    public uint? CurrentUserId => null;

    public string? CurrentRoleName => null;

    public bool CanManageMedicines => false;

    public string AccessDeniedMessage =>
        "Write operations are disabled because no authenticated Administrator or Pharmacist session is available. " +
        "Sign in once the authentication module (Member 1) is integrated.";
}

/// <summary>
/// Role-based authorization adapter for use once Member 1 provides authenticated user session state
/// (and for automated permission testing).
/// </summary>
public sealed class RoleBasedInventoryAuthorizationProvider : IInventoryAuthorizationProvider
{
    public RoleBasedInventoryAuthorizationProvider(bool isAuthenticated, uint? currentUserId, string? currentRoleName)
    {
        IsAuthenticated = isAuthenticated;
        CurrentUserId = isAuthenticated ? currentUserId : null;
        CurrentRoleName = isAuthenticated ? currentRoleName?.Trim() : null;
    }

    public bool IsAuthenticated { get; }

    public uint? CurrentUserId { get; }

    public string? CurrentRoleName { get; }

    public bool CanManageMedicines =>
        IsAuthenticated &&
        (string.Equals(CurrentRoleName, "Administrator", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(CurrentRoleName, "Pharmacist", StringComparison.OrdinalIgnoreCase));

    public string AccessDeniedMessage => !IsAuthenticated
        ? "This action requires an authenticated user session."
        : $"Role '{CurrentRoleName ?? "Unknown"}' is not permitted to add, edit, or deactivate medicines. " +
          "Only Administrator and Pharmacist roles are authorized.";
}
