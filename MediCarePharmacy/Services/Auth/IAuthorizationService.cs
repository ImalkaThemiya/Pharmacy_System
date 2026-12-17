using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Navigation;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Centralized Role-Based Access Control (RBAC) service used across UI navigation,
/// ViewModels, and protected business service operations.
/// </summary>
public interface IAuthorizationService
{
    event EventHandler? AuthorizationChanged;

    bool IsAuthenticated();

    uint? GetCurrentUserId();

    uint RequireAuthenticatedUserId();

    bool IsInRole(string roleName);

    bool IsInRole(SystemRole role);

    bool HasPermission(Permission permission);

    bool HasAnyPermission(params Permission[] permissions);

    bool CanAccessNavigation(NavigationKey navigationKey);

    IReadOnlySet<Permission> GetAssignedPermissions();

    void RequirePermission(Permission permission);

    /// <summary>
    /// Revalidates live user and role status against persistence before authorizing
    /// a sensitive business operation. Fails closed on inactive state or verification failure.
    /// </summary>
    Task RequirePermissionAsync(Permission permission, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revalidates live user/role status and required permission, then returns the
    /// verified authenticated <c>UserId</c> from the active session (never trusting UI-supplied IDs).
    /// </summary>
    Task<uint> RequireAuthenticatedUserIdAsync(Permission permission, CancellationToken cancellationToken = default);
}
