using System.Globalization;
using System.Security.Cryptography;
using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Generates collision-resistant, concurrency-safe purchase numbers compatible with
/// <c>purchases.purchase_number VARCHAR(40)</c> and <c>uq_purchases_number</c> without
/// relying on <c>MAX(purchase_id) + 1</c>, row counts, timestamps alone, or extra sequence tables.
/// Format: <c>PO-YYYYMMDD-XXXXXXXXXX</c> (22 characters, 40 bits of CSPRNG entropy per day).
/// </summary>
public sealed class PurchaseNumberGenerator
{
    public const int RandomByteLength = 5; // 10 uppercase hex chars = 40 bits of entropy

    private readonly Func<DateTime> _clock;

    public PurchaseNumberGenerator(Func<DateTime>? clock = null)
    {
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    public string Generate()
    {
        DateTime now = _clock();
        Span<byte> randomBytes = stackalloc byte[RandomByteLength];
        RandomNumberGenerator.Fill(randomBytes);

        string randomHex = Convert.ToHexString(randomBytes);
        string candidate = $"PO-{now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{randomHex}";

        if (candidate.Length > Purchase.MaxPurchaseNumberLength)
        {
            throw new InvalidOperationException(
                $"Generated purchase number exceeds maximum length of {Purchase.MaxPurchaseNumberLength} characters.");
        }

        return candidate;
    }
}
