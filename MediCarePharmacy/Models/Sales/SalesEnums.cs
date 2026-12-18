namespace MediCarePharmacy.Models.Sales;

/// <summary>
/// Sale lifecycle statuses corresponding 1:1 with <c>sales.status</c> in MySQL
/// (<c>ENUM('COMPLETED','VOIDED')</c>).
/// </summary>
public enum SaleStatus
{
    Completed = 1,
    Voided = 2
}

/// <summary>
/// Supported payment methods corresponding 1:1 with <c>payments.payment_method</c> in MySQL
/// (<c>ENUM('CASH','CARD','BANK_TRANSFER','MOBILE_PAYMENT')</c>).
/// </summary>
public enum PaymentMethod
{
    Cash = 1,
    Card = 2,
    BankTransfer = 3,
    MobilePayment = 4
}

/// <summary>
/// Payment settlement statuses corresponding 1:1 with <c>payments.payment_status</c> in MySQL
/// (<c>ENUM('PAID','REFUNDED')</c>).
/// </summary>
public enum PaymentStatus
{
    Paid = 1,
    Refunded = 2
}

/// <summary>
/// Explicit string conversion helpers between Member 04 enums and MySQL <c>ENUM</c> literals.
/// Never relies on numeric enum ordinals.
/// </summary>
public static class SalesEnumMapper
{
    public static string ToDbValue(this SaleStatus status) => status switch
    {
        SaleStatus.Completed => "COMPLETED",
        SaleStatus.Voided => "VOIDED",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported sale status.")
    };

    public static SaleStatus ParseSaleStatus(string? dbValue)
    {
        if (!TryParseSaleStatus(dbValue, out SaleStatus parsed))
        {
            throw new ArgumentOutOfRangeException(nameof(dbValue), dbValue, "Unknown database sale status.");
        }

        return parsed;
    }

    public static bool TryParseSaleStatus(string? dbValue, out SaleStatus status)
    {
        string? normalized = dbValue?.Trim();
        if (string.Equals(normalized, "COMPLETED", StringComparison.OrdinalIgnoreCase))
        {
            status = SaleStatus.Completed;
            return true;
        }

        if (string.Equals(normalized, "VOIDED", StringComparison.OrdinalIgnoreCase))
        {
            status = SaleStatus.Voided;
            return true;
        }

        status = default;
        return false;
    }

    public static string ToDisplayLabel(this SaleStatus status) => status switch
    {
        SaleStatus.Completed => "Completed",
        SaleStatus.Voided => "Voided",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported sale status.")
    };

    public static string ToDbValue(this PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "CASH",
        PaymentMethod.Card => "CARD",
        PaymentMethod.BankTransfer => "BANK_TRANSFER",
        PaymentMethod.MobilePayment => "MOBILE_PAYMENT",
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Unsupported payment method.")
    };

    public static PaymentMethod ParsePaymentMethod(string? dbValue)
    {
        if (!TryParsePaymentMethod(dbValue, out PaymentMethod parsed))
        {
            throw new ArgumentOutOfRangeException(nameof(dbValue), dbValue, "Unknown database payment method.");
        }

        return parsed;
    }

    public static bool TryParsePaymentMethod(string? dbValue, out PaymentMethod method)
    {
        string? normalized = dbValue?.Trim();
        if (string.Equals(normalized, "CASH", StringComparison.OrdinalIgnoreCase))
        {
            method = PaymentMethod.Cash;
            return true;
        }

        if (string.Equals(normalized, "CARD", StringComparison.OrdinalIgnoreCase))
        {
            method = PaymentMethod.Card;
            return true;
        }

        if (string.Equals(normalized, "BANK_TRANSFER", StringComparison.OrdinalIgnoreCase))
        {
            method = PaymentMethod.BankTransfer;
            return true;
        }

        if (string.Equals(normalized, "MOBILE_PAYMENT", StringComparison.OrdinalIgnoreCase))
        {
            method = PaymentMethod.MobilePayment;
            return true;
        }

        method = default;
        return false;
    }

    public static string ToDisplayLabel(this PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "Cash",
        PaymentMethod.Card => "Card",
        PaymentMethod.BankTransfer => "Bank Transfer",
        PaymentMethod.MobilePayment => "Mobile Payment",
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Unsupported payment method.")
    };

    /// <summary>
    /// Mirrors MySQL constraint <c>chk_payments_non_cash_change</c>:
    /// only <see cref="PaymentMethod.Cash"/> permits non-zero change.
    /// </summary>
    public static bool AllowsChange(this PaymentMethod method) => method == PaymentMethod.Cash;

    public static string ToDbValue(this PaymentStatus status) => status switch
    {
        PaymentStatus.Paid => "PAID",
        PaymentStatus.Refunded => "REFUNDED",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported payment status.")
    };

    public static PaymentStatus ParsePaymentStatus(string? dbValue)
    {
        if (!TryParsePaymentStatus(dbValue, out PaymentStatus parsed))
        {
            throw new ArgumentOutOfRangeException(nameof(dbValue), dbValue, "Unknown database payment status.");
        }

        return parsed;
    }

    public static bool TryParsePaymentStatus(string? dbValue, out PaymentStatus status)
    {
        string? normalized = dbValue?.Trim();
        if (string.Equals(normalized, "PAID", StringComparison.OrdinalIgnoreCase))
        {
            status = PaymentStatus.Paid;
            return true;
        }

        if (string.Equals(normalized, "REFUNDED", StringComparison.OrdinalIgnoreCase))
        {
            status = PaymentStatus.Refunded;
            return true;
        }

        status = default;
        return false;
    }

    public static string ToDisplayLabel(this PaymentStatus status) => status switch
    {
        PaymentStatus.Paid => "Paid",
        PaymentStatus.Refunded => "Refunded",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported payment status.")
    };
}
