using System.Windows;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Reports;
using MediCarePharmacy.Views;
using MediCarePharmacy.Views.Inventory;
using MediCarePharmacy.Views.Inventory.Dialogs;
using MediCarePharmacy.Views.Inventory.SubViews;
using MediCarePharmacy.Views.Reports;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Headless WPF STA layout and binding checks across minimum (1024x680) and standard (1440x900) sizes.
/// </summary>
internal static class WpfLayoutSmokeTests
{
    public static void RunAll(Action<string, bool, string> record)
    {
        RunCase("UI-01: Shell navigation & window resize (1024x680 and 1440x900)", () =>
        {
            App app = new();
            app.InitializeComponent();

            // Verify Member 1's unauthenticated MainWindow guard blocks opening without a session
            SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            bool blockedWithoutSession = false;
            try
            {
                _ = new MainWindow();
            }
            catch (InvalidOperationException)
            {
                blockedWithoutSession = true;
            }
            TestAssert.True(blockedWithoutSession, "MainWindow should require an authenticated session.");

            // Initialize a test Pharmacist session for shell layout & Member 2 route verification
            ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
            {
                UserId = 100,
                RoleId = 2,
                RoleName = SystemRoleNames.Pharmacist,
                IsRoleActive = true,
                Username = "ui_smoke_pharmacist",
                FullName = "UI Smoke Pharmacist",
                IsActive = true
            }, DateTime.UtcNow);

            try
            {
                MainWindow mainWindow = new();
                MainViewModel shellVm = (MainViewModel)mainWindow.DataContext;

                foreach (Size size in new[] { new Size(1024, 680), new Size(1440, 900) })
                {
                    mainWindow.Measure(size);
                    mainWindow.Arrange(new Rect(size));
                }

                foreach (NavigationKey key in new[] { NavigationKey.Medicines, NavigationKey.Inventory, NavigationKey.Reports })
                {
                    shellVm.NavigateCommand.Execute(key);
                    TestAssert.True(shellVm.CurrentViewModel is not null, $"Navigation to {key} failed.");
                }

                shellVm.Detach();
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);

        RunCase("UI-02: All Member 02 views, sub-tabs, and 4 modal dialogs measure cleanly", () =>
        {
            MedicinesView medView = new();
            MedicinesViewModel medVm = new();
            medView.DataContext = medVm;
            foreach (string tab in new[] { "Catalog", "Categories" })
            {
                medVm.SelectSectionCommand.Execute(tab);
                medView.Measure(new Size(740, 560)); // Exact 1024px minimum content width
                medView.Measure(new Size(1160, 760));
            }

            InventoryView invView = new();
            InventoryViewModel invVm = new();
            invView.DataContext = invVm;
            foreach (string tab in new[] { "Overview", "Batches", "Alerts", "Movements", "Reports" })
            {
                invVm.SelectSectionCommand.Execute(tab);
                invView.Measure(new Size(740, 560));
                invView.Measure(new Size(1160, 760));
            }

            ReportsView reportsView = new();
            ReportsViewModel reportsVm = new();
            reportsView.DataContext = reportsVm;
            foreach (string sec in new[] { "Inventory", "Purchasing", "Financial" })
            {
                reportsVm.SelectReportSectionCommand.Execute(sec);
                reportsView.Measure(new Size(740, 560));
            }

            // Verify all 4 modal dialogs instantiate and measure cleanly
            DatabaseConnection db = new();
            IInventoryAuthorizationProvider deny = new DefaultDenyInventoryAuthorizationProvider();
            MedicineCategoryRepository catRepo = new(db);
            MedicineRepository medRepo = new(db);
            MedicineBatchRepository batchRepo = new(db);
            StockMovementRepository movRepo = new(db);
            MedicineService medSvc = new(medRepo, catRepo, deny);
            MedicineCategoryService catSvc = new(catRepo, deny);
            MedicineBatchService batchSvc = new(batchRepo, deny);
            InventoryStockService stockSvc = new(db, batchRepo, movRepo, deny);

            MedicineCategory sampleCat = new() { CategoryId = 1, CategoryName = "Analgesics", IsActive = true };
            BatchInventoryItem sampleBatch = new(1, 1, "MED-1", "Gen", "Brand", "500mg", "Tab", true, 1, "Sup", null, null, "B-1",
                DateOnly.FromDateTime(DateTime.Today.AddDays(-30)), DateOnly.FromDateTime(DateTime.Today.AddDays(90)), 90, 5m, 8m, 100, 50, true);
            BatchDetailItem sampleDetail = new(sampleBatch, null, false, 1, DateTime.Now, DateTime.Now);

            new MedicineFormDialog(new MedicineFormViewModel(medSvc, new[] { sampleCat }, MedicineFormMode.Add)).Measure(new Size(680, 640));
            new CategoryFormDialog(new CategoryFormViewModel(catSvc, CategoryFormMode.Add)).Measure(new Size(520, 440));
            new BatchDetailsDialog(new BatchDetailsViewModel(batchSvc, sampleDetail, BatchDialogMode.View)).Measure(new Size(660, 630));
            new StockAdjustmentDialog(new StockAdjustmentViewModel(stockSvc, new DialogService(), deny, sampleBatch)).Measure(new Size(560, 560));
        }, record);
    }

    private static void RunCase(string name, Action test, Action<string, bool, string> record)
    {
        try
        {
            test();
            record(name, true, "Passed");
        }
        catch (Exception ex)
        {
            record(name, false, ex.Message);
        }
    }
}
