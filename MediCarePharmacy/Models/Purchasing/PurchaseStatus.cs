namespace MediCarePharmacy.Models.Purchasing;

/// <summary>
/// Purchase lifecycle statuses corresponding 1:1 with <c>purchases.status</c> in MySQL.
/// Note: Initial Member 03 implementation supports immediate <see cref="Received"/> intake;
/// <see cref="Pending"/> and <see cref="Cancelled"/> workflows remain deferred pending team approval.
/// </summary>
public enum PurchaseStatus
{
    Pending = 1,
    Received = 2,
    Cancelled = 3
}

/// <summary>
/// Explicit string conversion helpers between <see cref="PurchaseStatus"/> and MySQL <c>ENUM</c> literals.
/// </summary>
public static class PurchaseStatusMapper
{
    public static string ToDbValue(this PurchaseStatus status) => status switch
    {
        PurchaseStatus.Pending => "PENDING",
        PurchaseStatus.Received => "RECEIVED",
        PurchaseStatus.Cancelled => "CANCELLED",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported purchase status.")
    };

    public static PurchaseStatus Parse(string? dbValue)
    {
        if (!TryParse(dbValue, out PurchaseStatus parsed))
        {
            throw new ArgumentOutOfRangeException(nameof(dbValue), dbValue, "Unknown database purchase status.");
        }

        return parsed;
    }

    public static bool TryParse(string? dbValue, out PurchaseStatus status)
    {
        if (string.Equals(dbValue?.Trim(), "PENDING", StringComparison.OrdinalIgnoreCase))
        {
            status = PurchaseStatus.Pending;
            return true;
        }

        if (string.Equals(dbValue?.Trim(), "RECEIVED", StringComparison.OrdinalIgnoreCase))
        {
            status = PurchaseStatus.Received;
            return true;
        }

        if (string.Equals(dbValue?.Trim(), "CANCELLED", StringComparison.OrdinalIgnoreCase))
        {
            status = PurchaseStatus.Cancelled;
            return true;
        }

        status = default;
        return false;
    }

    public static string ToDisplayLabel(this PurchaseStatus status) => status switch
    {
        PurchaseStatus.Pending => "Pending",
        PurchaseStatus.Received => "Received",
        PurchaseStatus.Cancelled => "Cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported purchase status.")
    };
}
