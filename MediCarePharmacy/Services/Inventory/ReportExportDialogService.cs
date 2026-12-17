using Microsoft.Win32;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// WPF SaveFileDialog wrapper for exporting CSV inventory reports.
/// </summary>
public sealed class ReportExportDialogService : IReportExportDialogService
{
    public string? ShowSaveCsvDialog(string defaultFileName)
    {
        SaveFileDialog dialog = new()
        {
            Title = "Export Inventory Report to CSV",
            Filter = "CSV Files (*.csv)|*.csv|All Files (*.*)|*.*",
            DefaultExt = ".csv",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = string.IsNullOrWhiteSpace(defaultFileName)
                ? $"MediCarePharmacy_Report_{DateTime.Now:yyyyMMdd_HHmm}.csv"
                : defaultFileName
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
