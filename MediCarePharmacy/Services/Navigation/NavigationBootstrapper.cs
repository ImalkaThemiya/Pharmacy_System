using MediCarePharmacy.ViewModels.Admin;
using MediCarePharmacy.ViewModels.Dashboard;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Reports;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Services.Navigation;

/// <summary>
/// Central module registration hub for MVVM navigation.
/// Each team member can update only their module's registration line(s) here without modifying unrelated modules.
/// </summary>
public static class NavigationBootstrapper
{
    public static INavigationService CreateConfiguredNavigationService()
    {
        NavigationService navigationService = new();
        RegisterModules(navigationService);
        return navigationService;
    }

    public static void RegisterModules(INavigationService navigationService)
    {
        ArgumentNullException.ThrowIfNull(navigationService);

        // Shared Shell — Dashboard & Cross-Module Reports
        navigationService.Register(NavigationKey.Dashboard, () => new DashboardViewModel());
        navigationService.Register(NavigationKey.Reports, () => new ReportsViewModel());

        // Member 1 — Authentication, User Management, Administration & Settings
        navigationService.Register(NavigationKey.Users, () => new UsersViewModel());
        navigationService.Register(NavigationKey.Settings, () => new SettingsViewModel());

        // Member 2 — Medicines, Categories, Inventory, Batches, Expiry & Alerts
        navigationService.Register(NavigationKey.Medicines, () => new MedicinesViewModel());
        navigationService.Register(NavigationKey.Inventory, () => new InventoryViewModel());

        // Member 3 — Suppliers, Purchases, Stock Receiving & Purchase Reports
        navigationService.Register(NavigationKey.Suppliers, () => new SuppliersViewModel());
        navigationService.Register(NavigationKey.Purchases, () => new PurchasesViewModel());

        // Member 4 — Sales/POS, Billing, Customers, Payments & Financial Reports
        navigationService.Register(NavigationKey.SalesPos, () => new SalesPosViewModel());
        navigationService.Register(NavigationKey.Customers, () => new CustomersViewModel());
    }
}
