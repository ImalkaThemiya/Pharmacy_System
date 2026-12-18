using System.Collections.ObjectModel;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Navigation;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Centralized role-to-permission policy table derived from <c>Database/BusinessRules.md</c>.
/// Resolves permissions by canonical role name (<see cref="SystemRoleNames"/>), never hardcoded role IDs.
/// </summary>
public static class RolePermissionMatrix
{
    private static readonly IReadOnlySet<Permission> EmptyPermissions =
        new ReadOnlySet<Permission>(new HashSet<Permission>());

    private static readonly IReadOnlySet<Permission> AdministratorPermissions =
        new ReadOnlySet<Permission>(new HashSet<Permission>(Enum.GetValues<Permission>()));

    private static readonly IReadOnlySet<Permission> PharmacistPermissions =
        new ReadOnlySet<Permission>(new HashSet<Permission>
        {
            Permission.AccessDashboard,
            Permission.ViewMedicines,
            Permission.ManageMedicines,
            Permission.ManageCategories,
            Permission.ViewInventory,
            Permission.ManageInventory,
            Permission.AdjustStock,
            Permission.ManageExpiry,
            Permission.ManageSuppliers,
            Permission.ManagePurchases,
            Permission.ReceiveStock,
            Permission.ProcessSales,
            Permission.ManageCustomers,
            Permission.ManagePayments,
            Permission.ViewInventoryReports,
            Permission.ViewPurchaseReports,
            Permission.ManageOwnProfile
        });

    private static readonly IReadOnlySet<Permission> CashierPermissions =
        new ReadOnlySet<Permission>(new HashSet<Permission>
        {
            Permission.AccessDashboard,
            Permission.ViewMedicines,
            Permission.ViewInventory,
            Permission.ProcessSales,
            Permission.ManageCustomers,
            Permission.ManagePayments,
            Permission.ManageOwnProfile
        });

    private static readonly IReadOnlySet<Permission> InventoryManagerPermissions =
        new ReadOnlySet<Permission>(new HashSet<Permission>
        {
            Permission.AccessDashboard,
            Permission.ViewMedicines,
            Permission.ViewInventory,
            Permission.ManageInventory,
            Permission.AdjustStock,
            Permission.ManageExpiry,
            Permission.ManageSuppliers,
            Permission.ManagePurchases,
            Permission.ReceiveStock,
            Permission.ViewInventoryReports,
            Permission.ViewPurchaseReports,
            Permission.ManageOwnProfile
        });

    private static readonly IReadOnlyDictionary<NavigationKey, IReadOnlyList<Permission>> NavigationRequirements =
        new Dictionary<NavigationKey, IReadOnlyList<Permission>>
        {
            [NavigationKey.Dashboard] = [Permission.AccessDashboard],
            [NavigationKey.Medicines] = [Permission.ViewMedicines],
            [NavigationKey.Inventory] = [Permission.ViewInventory],
            [NavigationKey.Suppliers] = [Permission.ManageSuppliers],
            [NavigationKey.Purchases] = [Permission.ManagePurchases],
            [NavigationKey.SalesPos] = [Permission.ProcessSales],
            [NavigationKey.Customers] = [Permission.ManageCustomers],
            [NavigationKey.Users] = [Permission.ManageUsers],
            [NavigationKey.Reports] =
            [
                Permission.ViewInventoryReports,
                Permission.ViewPurchaseReports,
                Permission.ViewFinancialReports
            ],
            [NavigationKey.Settings] = [Permission.ManageApplicationSettings],
            [NavigationKey.Profile] = [Permission.ManageOwnProfile]
        };

    public static IReadOnlySet<Permission> GetPermissionsForRole(string? roleName)
    {
        if (!SystemRoleNames.TryParse(roleName, out SystemRole role))
        {
            return EmptyPermissions;
        }

        return GetPermissionsForRole(role);
    }

    public static IReadOnlySet<Permission> GetPermissionsForRole(SystemRole role) => role switch
    {
        SystemRole.Administrator => AdministratorPermissions,
        SystemRole.Pharmacist => PharmacistPermissions,
        SystemRole.Cashier => CashierPermissions,
        SystemRole.InventoryManager => InventoryManagerPermissions,
        _ => EmptyPermissions
    };

    public static IReadOnlyList<Permission> GetRequiredPermissionsForNavigation(NavigationKey key)
    {
        return NavigationRequirements.TryGetValue(key, out IReadOnlyList<Permission>? permissions)
            ? permissions
            : Array.Empty<Permission>();
    }
}
