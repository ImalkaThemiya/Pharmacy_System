namespace MediCarePharmacy.Models;

/// <summary>
/// Represents the fixed system roles seeded in the <c>roles</c> table.
/// </summary>
public enum SystemRole
{
    Administrator = 1,
    Pharmacist = 2,
    Cashier = 3,
    InventoryManager = 4
}

/// <summary>
/// Canonical role name constants matching <c>roles.role_name</c> in MySQL.
/// </summary>
public static class SystemRoleNames
{
    public const string Administrator = "Administrator";
    public const string Pharmacist = "Pharmacist";
    public const string Cashier = "Cashier";
    public const string InventoryManager = "Inventory Manager";

    public static string ToRoleName(SystemRole role) => role switch
    {
        SystemRole.Administrator => Administrator,
        SystemRole.Pharmacist => Pharmacist,
        SystemRole.Cashier => Cashier,
        SystemRole.InventoryManager => InventoryManager,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unsupported system role.")
    };

    public static bool TryParse(string? roleName, out SystemRole role)
    {
        if (string.Equals(roleName?.Trim(), Administrator, StringComparison.OrdinalIgnoreCase))
        {
            role = SystemRole.Administrator;
            return true;
        }

        if (string.Equals(roleName?.Trim(), Pharmacist, StringComparison.OrdinalIgnoreCase))
        {
            role = SystemRole.Pharmacist;
            return true;
        }

        if (string.Equals(roleName?.Trim(), Cashier, StringComparison.OrdinalIgnoreCase))
        {
            role = SystemRole.Cashier;
            return true;
        }

        if (string.Equals(roleName?.Trim(), InventoryManager, StringComparison.OrdinalIgnoreCase))
        {
            role = SystemRole.InventoryManager;
            return true;
        }

        role = default;
        return false;
    }
}
