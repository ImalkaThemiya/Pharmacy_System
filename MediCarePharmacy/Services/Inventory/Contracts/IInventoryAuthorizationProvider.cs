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
    /// True only when an authenticated user holds <c>Permission.ManageMedicines</c> (Administrator or Pharmacist).
    /// </summary>
    bool CanManageMedicines { get; }

    /// <summary>
    /// True only when an authenticated user holds <c>Permission.ManageCategories</c> (Administrator or Pharmacist).
    /// </summary>
    bool CanManageCategories => CanManageMedicines;

    /// <summary>
    /// True when an authenticated user holds <c>Permission.ManageInventory</c> (Administrator, Pharmacist, or Inventory Manager).
    /// </summary>
    bool CanManageInventory => CanManageMedicines;

    /// <summary>
    /// True when an authenticated user holds <c>Permission.AdjustStock</c> (Administrator, Pharmacist, or Inventory Manager).
    /// </summary>
    bool CanAdjustStock => CanManageMedicines;

    /// <summary>
    /// True when an authenticated user holds <c>Permission.ManageExpiry</c> (Administrator, Pharmacist, or Inventory Manager).
    /// </summary>
    bool CanManageExpiry => CanManageMedicines;

    /// <summary>
    /// True when an authenticated user holds <c>Permission.ReceiveStock</c> (Administrator, Pharmacist, or Inventory Manager).
    /// </summary>
    bool CanReceiveStock => CanManageMedicines;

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

    public bool CanManageCategories => false;

    public bool CanManageInventory => false;

    public bool CanAdjustStock => false;

    public bool CanManageExpiry => false;

    public bool CanReceiveStock => false;

    public string AccessDeniedMessage =>
        "Write operations are disabled because no authenticated authorized session is available. " +
        "Sign in with an authorized pharmacy account.";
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

    public bool CanManageCategories => CanManageMedicines;

    public bool CanManageInventory =>
        CanManageMedicines ||
        (IsAuthenticated && string.Equals(CurrentRoleName, "Inventory Manager", StringComparison.OrdinalIgnoreCase));

    public bool CanAdjustStock => CanManageInventory;

    public bool CanManageExpiry => CanManageInventory;

    public bool CanReceiveStock => CanManageInventory;

    public string AccessDeniedMessage => !IsAuthenticated
        ? "This action requires an authenticated user session."
        : $"Role '{CurrentRoleName ?? "Unknown"}' is not authorized to perform this operation.";
}
