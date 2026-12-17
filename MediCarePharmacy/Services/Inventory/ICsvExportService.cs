namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Reusable CSV export contract for Member 02 inventory reports.
/// Uses UTF-8 with BOM and RFC-4180 escaping without introducing external dependencies.
/// </summary>
public interface ICsvExportService
{
    Task ExportAsync(
        string filePath,
        IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string?>> rows,
        CancellationToken cancellationToken = default);
}
