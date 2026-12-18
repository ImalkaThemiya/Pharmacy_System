using System.Globalization;
using System.Security.Cryptography;
using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Generates collision-resistant, concurrency-safe invoice numbers compatible with
/// <c>sales.invoice_number VARCHAR(40)</c> and <c>uq_sales_invoice_number</c> without
/// relying on <c>MAX(sale_id) + 1</c>, row counts, or extra sequence tables.
/// Format: <c>INV-YYYYMMDD-XXXXXXXXXX</c> (23 characters, 40 bits of CSPRNG entropy per day).
/// </summary>
public sealed class InvoiceNumberGenerator
{
    public const int RandomByteLength = 5; // 10 uppercase hex chars

    private readonly Func<DateTime> _clock;

    public InvoiceNumberGenerator(Func<DateTime>? clock = null)
    {
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    public string Generate()
    {
        DateTime now = _clock();
        Span<byte> randomBytes = stackalloc byte[RandomByteLength];
        RandomNumberGenerator.Fill(randomBytes);

        string randomHex = Convert.ToHexString(randomBytes);
        string candidate = $"INV-{now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{randomHex}";

        if (candidate.Length > Sale.MaxInvoiceNumberLength)
        {
            throw new InvalidOperationException(
                $"Generated invoice number exceeds maximum length of {Sale.MaxInvoiceNumberLength} characters.");
        }

        return candidate;
    }
}
