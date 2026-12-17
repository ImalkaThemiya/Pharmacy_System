using System.IO;
using System.Text;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// RFC-4180 compliant UTF-8 (with BOM for Excel compatibility) CSV writer.
/// </summary>
public sealed class CsvExportService : ICsvExportService
{
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);

    public async Task ExportAsync(
        string filePath,
        IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string?>> rows,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A valid export file path is required.", nameof(filePath));
        }

        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);

        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using StreamWriter writer = new(filePath, append: false, Utf8WithBom);
        await writer.WriteLineAsync(FormatCsvLine(headers)).ConfigureAwait(false);

        foreach (IReadOnlyList<string?> row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(FormatCsvLine(row)).ConfigureAwait(false);
        }

        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static string FormatCsvLine(IReadOnlyList<string?> fields)
    {
        StringBuilder builder = new();
        for (int i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append(EscapeField(fields[i]));
        }

        return builder.ToString();
    }

    private static string EscapeField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        bool needsQuotes = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0
            || char.IsWhiteSpace(value[0])
            || char.IsWhiteSpace(value[^1]);

        if (!needsQuotes)
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
