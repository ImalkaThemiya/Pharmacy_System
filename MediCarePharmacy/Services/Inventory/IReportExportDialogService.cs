namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Abstraction for prompting the user to select a CSV export file destination.
/// </summary>
public interface IReportExportDialogService
{
    string? ShowSaveCsvDialog(string defaultFileName);
}
