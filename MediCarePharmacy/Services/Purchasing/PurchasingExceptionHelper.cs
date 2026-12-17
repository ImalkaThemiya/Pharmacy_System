using MySqlConnector;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Translates <see cref="MySqlException"/> and transient database failures for Member 03
/// (Suppliers &amp; Purchases) into safe, user-friendly domain exceptions without exposing
/// SQL statements, credentials, or sensitive connection strings.
/// </summary>
internal static class PurchasingExceptionHelper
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
        string safeContext = string.IsNullOrWhiteSpace(entityContext) ? "purchasing record" : entityContext.Trim();
        string message = rawMessage ?? string.Empty;

        // Check constraints (MySQL 8.0+ error 3819)
        if (errorNumber == 3819)
        {
            return new InvalidOperationException(
                $"One or more values for {safeContext} violated database validation rules. Please verify all inputs.",
                innerException);
        }

        // Lock wait timeout (1205) / Deadlock (1213)
        if (errorNumber is 1205 or 1213)
        {
            return new InvalidOperationException(
                $"The {safeContext} operation conflicted with another concurrent transaction or timed out. Please retry.",
                innerException);
        }

        // Connection / authentication / timeout failures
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
                $"This {safeContext} is referenced by historical records and cannot be deleted. Use deactivation instead.",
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

    /// <summary>
    /// Preserves non-database domain/cancellation exceptions while translating <see cref="MySqlException"/>
    /// and <see cref="TimeoutException"/> consistently.
    /// </summary>
    public static Exception TranslateException(Exception ex, string entityContext)
    {
        ArgumentNullException.ThrowIfNull(ex);

        if (ex is MySqlException mysqlEx)
        {
            return TranslateMySqlException(mysqlEx, entityContext);
        }

        if (ex is TimeoutException)
        {
            string safeContext = string.IsNullOrWhiteSpace(entityContext) ? "purchasing operation" : entityContext.Trim();
            return new InvalidOperationException(
                $"The {safeContext} timed out before completing. Please verify connectivity and retry.",
                ex);
        }

        return ex;
    }

    private static string BuildDuplicateKeyMessage(string rawMessage, string entityContext)
    {
        if (rawMessage.Contains("uq_suppliers_code", StringComparison.OrdinalIgnoreCase))
        {
            return "A supplier with this code already exists.";
        }

        if (rawMessage.Contains("uq_suppliers_name", StringComparison.OrdinalIgnoreCase))
        {
            return "A supplier with this name already exists.";
        }

        if (rawMessage.Contains("uq_purchases_number", StringComparison.OrdinalIgnoreCase))
        {
            return "This purchase number already exists.";
        }

        if (rawMessage.Contains("uq_purchase_items_line", StringComparison.OrdinalIgnoreCase))
        {
            return "This medicine and batch combination is already listed in this purchase.";
        }

        if (rawMessage.Contains("uq_medicine_batches_med_batch", StringComparison.OrdinalIgnoreCase))
        {
            return "A batch with this medicine and batch number already exists. Review the batch information before recording this purchase.";
        }

        if (rawMessage.Contains("uq_medicine_batches_purchase_item", StringComparison.OrdinalIgnoreCase))
        {
            return "This purchase item has already been associated with a medicine batch.";
        }

        return $"A duplicate record conflict occurred while saving {entityContext}.";
    }
}
