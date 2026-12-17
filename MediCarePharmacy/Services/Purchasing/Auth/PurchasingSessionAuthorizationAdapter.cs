using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.Services.Purchasing.Auth;

/// <summary>
/// Purchasing-scoped adapter bridging Member 01's <see cref="IAuthorizationService"/> and
/// <see cref="ISessionService"/> to Member 02's <see cref="IInventoryAuthorizationProvider"/>.
/// Evaluates live session and permission state on every access without caching across logouts,
/// preserves exact <see cref="Permission.ManageMedicines"/> semantics, and does not replace
/// live DB revalidation (<c>RequireAuthenticatedUserIdAsync</c>) in <see cref="IPurchaseService"/>.
/// </summary>
public sealed class PurchasingSessionAuthorizationAdapter : IInventoryAuthorizationProvider
{
    private readonly IAuthorizationService _authorizationService;
    private readonly ISessionService _sessionService;

    public PurchasingSessionAuthorizationAdapter()
        : this(AuthorizationService.Shared, SessionService.Shared)
    {
    }

    public PurchasingSessionAuthorizationAdapter(
        IAuthorizationService authorizationService,
        ISessionService sessionService)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
    }

    public bool IsAuthenticated =>
        _sessionService.HasValidSession()
        && _authorizationService.IsAuthenticated();

    public uint? CurrentUserId
    {
        get
        {
            if (!IsAuthenticated)
            {
                return null;
            }

            uint? authUserId = _authorizationService.GetCurrentUserId();
            uint? sessionUserId = _sessionService.UserId;

            if (!authUserId.HasValue || !sessionUserId.HasValue || authUserId.Value == 0 || authUserId.Value != sessionUserId.Value)
            {
                return null;
            }

            return authUserId.Value;
        }
    }

    public string? CurrentRoleName =>
        IsAuthenticated ? _sessionService.RoleName?.Trim() : null;

    /// <summary>
    /// Strictly maps to <see cref="Permission.ManageMedicines"/> without conflating it with
    /// <see cref="Permission.ReceiveStock"/> or <see cref="Permission.ManagePurchases"/>.
    /// Both approved purchasing roles (<see cref="SystemRole.Administrator"/> and
    /// <see cref="SystemRole.Pharmacist"/>) hold <see cref="Permission.ManageMedicines"/> in
    /// <see cref="RolePermissionMatrix"/>.
    /// </summary>
    public bool CanManageMedicines =>
        IsAuthenticated && _authorizationService.HasPermission(Permission.ManageMedicines);

    public string AccessDeniedMessage
    {
        get
        {
            if (!IsAuthenticated)
            {
                return "This action requires an active authenticated user session.";
            }

            if (!CanManageMedicines)
            {
                return $"Role '{CurrentRoleName ?? "Unknown"}' is not authorized for inventory batch intake. " +
                       "Only Administrator and Pharmacist roles are permitted.";
            }

            return AuthorizationDeniedException.DefaultMessage;
        }
    }
}
