namespace MediCarePharmacy.Models;

/// <summary>
/// Strongly typed application permissions aligned with <c>Database/BusinessRules.md</c>.
/// </summary>
public enum Permission
{
    // Shell & Overview
    AccessDashboard = 1,

    // Catalog & Inventory (Member 2)
    ViewMedicines = 2,
    ManageMedicines = 3,
    ManageCategories = 4,
    ViewInventory = 5,
    ManageInventory = 6,
    AdjustStock = 7,
    ManageExpiry = 8,

    // Suppliers & Purchasing (Member 3)
    ManageSuppliers = 9,
    ManagePurchases = 10,
    ReceiveStock = 11,

    // Sales / POS & Customers (Member 4)
    ProcessSales = 12,
    ManageCustomers = 13,
    ManagePayments = 14,
    VoidSales = 21,

    // Reporting (Cross-Module)
    ViewInventoryReports = 15,
    ViewPurchaseReports = 16,
    ViewFinancialReports = 17,

    // Administration & Profile (Member 1)
    ManageUsers = 18,
    ManageOwnProfile = 19,
    ManageApplicationSettings = 20
}
