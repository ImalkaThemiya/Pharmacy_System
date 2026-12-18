using MySqlConnector;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Translates <see cref="MySqlException"/> and transient database failures for Member 04
/// (Customers, Sales/POS, Payments &amp; Financial Reports) into safe, user-friendly domain
/// exceptions without exposing raw SQL, credentials, or sensitive connection details.
/// </summary>
internal static class SalesExceptionHelper
{
    public static Exception TranslateMySqlException(MySqlException ex, string entityContext)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return TranslateMySqlError(ex.ErrorCode, ex.Number, ex.Message, entityContext, ex);
    }

    internal static Exception TranslateMySqlError(
        MySqlErrorCode errorCode,
        int errorNumber,
        string? rawMessage,
        string entityContext,
        Exception? innerException = null)
    {
        string safeContext = string.IsNullOrWhiteSpace(entityContext) ? "sales record" : entityContext.Trim();
        string message = rawMessage ?? string.Empty;

        if (errorNumber == 3819)
        {
            return new InvalidOperationException(
                $"One or more values for {safeContext} violated database validation rules. Please verify all inputs.",
                innerException);
        }

        if (errorNumber is 1205 or 1213)
        {
            return new InvalidOperationException(
                $"The {safeContext} operation conflicted with another concurrent transaction or timed out. Please retry.",
                innerException);
        }

        if (errorCode == MySqlErrorCode.UnableToConnectToHost || errorNumber is 2002 or 2003)
        {
            return new InvalidOperationException(
                "Unable to reach MySQL Server. Confirm that MySQL is running and retry.",
                innerException);
        }

        if (errorCode == MySqlErrorCode.AccessDenied || errorNumber == 1045)
        {
            return new InvalidOperationException(
                "Database authentication failed. Verify MEDICARE_DB_USER and MEDICARE_DB_PASSWORD.",
                innerException);
        }

        if (errorCode == MySqlErrorCode.UnknownDatabase || errorNumber == 1049)
        {
            return new InvalidOperationException(
                "Database 'medicare_pharmacy' was not found. Execute the Phase 02 schema script in MySQL Workbench.",
                innerException);
        }

        if (errorCode == MySqlErrorCode.DuplicateKeyEntry || errorNumber == 1062)
        {
            return new InvalidOperationException(
                BuildDuplicateKeyMessage(message, safeContext),
                innerException);
        }

        if (errorCode is MySqlErrorCode.NoReferencedRow2 or MySqlErrorCode.NoReferencedRow || errorNumber is 1452 or 1216)
        {
            return new InvalidOperationException(
                $"The selected reference for {safeContext} does not exist. Refresh and choose a valid active record.",
                innerException);
        }

        if (errorCode is MySqlErrorCode.RowIsReferenced2 or MySqlErrorCode.RowIsReferenced || errorNumber is 1451 or 1217)
        {
            return new InvalidOperationException(
                $"This {safeContext} is referenced by historical sales records and cannot be deleted. Use deactivation instead.",
                innerException);
        }

        if (errorCode == MySqlErrorCode.CommandTimeoutExpired || message.Contains("timeout", StringComparison.OrdinalIgnoreCase))
        {
            return new InvalidOperationException(
                $"The database operation for {safeContext} timed out. Please verify database health and try again.",
                innerException);
        }

        return new InvalidOperationException(
            $"A database error occurred while processing {safeContext} (MySQL error {errorNumber} / {errorCode}).",
            innerException);
    }

    public static Exception TranslateException(Exception ex, string entityContext)
    {
        ArgumentNullException.ThrowIfNull(ex);

        if (ex is MySqlException mysqlEx)
        {
            return TranslateMySqlException(mysqlEx, entityContext);
        }

        if (ex is TimeoutException)
        {
            string safeContext = string.IsNullOrWhiteSpace(entityContext) ? "sales operation" : entityContext.Trim();
            return new InvalidOperationException(
                $"The {safeContext} timed out before completing. Please verify connectivity and retry.",
                ex);
        }

        return ex;
    }

    private static string BuildDuplicateKeyMessage(string rawMessage, string entityContext)
    {
        if (rawMessage.Contains("uq_customers_phone", StringComparison.OrdinalIgnoreCase))
        {
            return "A customer with this phone number already exists.";
        }

        if (rawMessage.Contains("uq_sales_invoice_number", StringComparison.OrdinalIgnoreCase))
        {
            return "This invoice number already exists.";
        }

        if (rawMessage.Contains("uq_sale_items_sale_batch", StringComparison.OrdinalIgnoreCase))
        {
            return "Duplicate batch line detected within the same sale invoice.";
        }

        return $"A duplicate record conflict occurred while saving {entityContext}.";
    }
}
