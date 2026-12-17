using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Navigation;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Deny-by-default RBAC implementation backed by the shared <see cref="ISessionService"/>
/// and live account/role revalidation for sensitive operations.
/// </summary>
public sealed class AuthorizationService : IAuthorizationService
{
    private static readonly Lazy<AuthorizationService> SharedInstance =
        new(() => new AuthorizationService(
            SessionService.Shared,
            SessionService.Shared,
            new DatabaseAccountStatusRevalidator(new DatabaseConnection())));

    private readonly ISessionService _sessionService;
    private readonly ISessionInitializer? _sessionInitializer;
    private readonly IAccountStatusRevalidator _accountStatusRevalidator;

    internal AuthorizationService(
        ISessionService sessionService,
        ISessionInitializer? sessionInitializer,
        IAccountStatusRevalidator accountStatusRevalidator)
    {
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _sessionInitializer = sessionInitializer;
        _accountStatusRevalidator = accountStatusRevalidator ?? throw new ArgumentNullException(nameof(accountStatusRevalidator));

        _sessionService.SessionChanged += OnSessionChanged;
    }

    public static AuthorizationService Shared => SharedInstance.Value;

    public event EventHandler? AuthorizationChanged;

    public bool IsAuthenticated()
    {
        if (!_sessionService.HasValidSession())
        {
            return false;
        }

        User? currentUser = _sessionService.GetCurrentUser();
        return currentUser is not null
            && currentUser.UserId > 0
            && currentUser.IsActive
            && currentUser.IsRoleActive
            && SystemRoleNames.TryParse(currentUser.RoleName, out _);
    }

    public uint? GetCurrentUserId()
    {
        return IsAuthenticated() ? _sessionService.UserId : null;
    }

    public uint RequireAuthenticatedUserId()
    {
        uint? userId = GetCurrentUserId();
        if (!userId.HasValue || userId.Value == 0)
        {
            throw new AuthorizationDeniedException("You must sign in to perform this action.");
        }

        return userId.Value;
    }

    public bool IsInRole(string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName) || !IsAuthenticated())
        {
            return false;
        }

        return string.Equals(_sessionService.RoleName?.Trim(), roleName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public bool IsInRole(SystemRole role) => IsInRole(SystemRoleNames.ToRoleName(role));

    public bool HasPermission(Permission permission)
    {
        if (!Enum.IsDefined(permission) || !IsAuthenticated())
        {
            return false;
        }

        IReadOnlySet<Permission> assigned = GetAssignedPermissions();
        return assigned.Contains(permission);
    }

    public bool HasAnyPermission(params Permission[] permissions)
    {
        if (permissions is null || permissions.Length == 0 || !IsAuthenticated())
        {
            return false;
        }

        IReadOnlySet<Permission> assigned = GetAssignedPermissions();
        foreach (Permission permission in permissions)
        {
            if (Enum.IsDefined(permission) && assigned.Contains(permission))
            {
                return true;
            }
        }

        return false;
    }

    public bool CanAccessNavigation(NavigationKey navigationKey)
    {
        if (!Enum.IsDefined(navigationKey) || !IsAuthenticated())
        {
            return false;
        }

        IReadOnlyList<Permission> requiredPermissions =
            RolePermissionMatrix.GetRequiredPermissionsForNavigation(navigationKey);

        if (requiredPermissions.Count == 0)
        {
            return false;
        }

        IReadOnlySet<Permission> assigned = GetAssignedPermissions();
        foreach (Permission permission in requiredPermissions)
        {
            if (assigned.Contains(permission))
            {
                return true;
            }
        }

        return false;
    }

    public IReadOnlySet<Permission> GetAssignedPermissions()
    {
        if (!IsAuthenticated())
        {
            return RolePermissionMatrix.GetPermissionsForRole(null);
        }

        return RolePermissionMatrix.GetPermissionsForRole(_sessionService.RoleName);
    }

    public void RequirePermission(Permission permission)
    {
        if (!HasPermission(permission))
        {
            throw new AuthorizationDeniedException(AuthorizationDeniedException.DefaultMessage, permission);
        }
    }

    public async Task RequirePermissionAsync(Permission permission, CancellationToken cancellationToken = default)
    {
        RequirePermission(permission);

        uint userId = RequireAuthenticatedUserId();
        AccountRevalidationResult revalidation = await _accountStatusRevalidator
            .RevalidateAsync(userId, cancellationToken)
            .ConfigureAwait(false);

        if (revalidation.Outcome == AccountRevalidationOutcome.AccountOrRoleInactiveOrMissing
            || revalidation.CurrentUser is null)
        {
            _sessionService.ClearSession(SessionEndReason.AccountOrRoleInvalidated);
            throw new AuthorizationDeniedException(
                "Your account or assigned role is no longer active. Please contact an administrator.",
                permission);
        }

        if (revalidation.Outcome == AccountRevalidationOutcome.VerificationUnavailable)
        {
            throw new AuthorizationDeniedException(
                "Unable to verify your authorization status right now. Please check database connectivity and try again.",
                permission);
        }

        // If the live role changed since sign-in, sync the session and re-evaluate.
        if (!string.Equals(revalidation.CurrentUser.RoleName, _sessionService.RoleName, StringComparison.OrdinalIgnoreCase)
            || revalidation.CurrentUser.RoleId != _sessionService.RoleId)
        {
            if (_sessionInitializer is not null)
            {
                DateTime timestamp = _sessionService.AuthenticatedAtUtc ?? DateTime.UtcNow;
                _sessionInitializer.InitializeSession(revalidation.CurrentUser, timestamp);
            }
            else
            {
                _sessionService.ClearSession(SessionEndReason.AccountOrRoleInvalidated);
                throw new AuthorizationDeniedException(AuthorizationDeniedException.DefaultMessage, permission);
            }
        }

        IReadOnlySet<Permission> livePermissions = RolePermissionMatrix.GetPermissionsForRole(revalidation.CurrentUser.RoleName);
        if (!Enum.IsDefined(permission) || !livePermissions.Contains(permission))
        {
            throw new AuthorizationDeniedException(AuthorizationDeniedException.DefaultMessage, permission);
        }
    }

    public async Task<uint> RequireAuthenticatedUserIdAsync(
        Permission permission,
        CancellationToken cancellationToken = default)
    {
        await RequirePermissionAsync(permission, cancellationToken).ConfigureAwait(false);
        return RequireAuthenticatedUserId();
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        AuthorizationChanged?.Invoke(this, EventArgs.Empty);
    }
}
