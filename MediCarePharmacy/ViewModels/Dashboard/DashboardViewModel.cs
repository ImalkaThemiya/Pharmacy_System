namespace MediCarePharmacy.ViewModels.Dashboard;

/// <summary>
/// Placeholder ViewModel for the main application Dashboard.
/// Live KPI metrics, sales overview, transactions, and alerts will be wired as team modules are implemented.
/// </summary>
public sealed class DashboardViewModel : BaseViewModel
{
    public DashboardViewModel()
    {
        PageTitle = "Dashboard";
        PageSubtitle = "Operational overview and live pharmacy indicators (development shell)";
    }

    public string TodaysSalesDisplay => "LKR —";
    public string TotalMedicinesDisplay => "—";
    public string LowStockItemsDisplay => "—";
    public string ExpiringMedicinesDisplay => "—";
}
