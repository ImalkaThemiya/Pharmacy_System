using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Translates <see cref="MySqlException"/> errors into clear, credential-safe user messages.
/// </summary>
internal static class InventoryExceptionHelper
{
    public static Exception TranslateMySqlException(MySqlException ex, string entityContext)
    {
        if (ex.Number == 3819)
        {
            return new InvalidOperationException(
                $"One or more values for {entityContext} violated database validation rules. Please verify all fields.", ex);
        }

        return ex.ErrorCode switch
        {
            MySqlErrorCode.DuplicateKeyEntry =>
                new InvalidOperationException(BuildDuplicateKeyMessage(ex.Message, entityContext), ex),

            MySqlErrorCode.NoReferencedRow2 or MySqlErrorCode.NoReferencedRow =>
                new InvalidOperationException(
                    $"The selected reference for {entityContext} does not exist. Please refresh and choose a valid item.", ex),

            MySqlErrorCode.RowIsReferenced2 or MySqlErrorCode.RowIsReferenced =>
                new InvalidOperationException(
                    $"This {entityContext} is referenced by existing records and cannot be removed. Use deactivation instead.", ex),

            MySqlErrorCode.UnableToConnectToHost =>
                new InvalidOperationException(
                    "Unable to reach MySQL Server. Confirm that MySQL is running and retry.", ex),

            MySqlErrorCode.AccessDenied =>
                new InvalidOperationException(
                    "Database authentication failed. Verify the MEDICARE_DB_PASSWORD environment variable.", ex),

            MySqlErrorCode.UnknownDatabase =>
                new InvalidOperationException(
                    "Database 'medicare_pharmacy' was not found. Execute the Phase 02 schema script in MySQL Workbench.", ex),

            _ =>
                new InvalidOperationException(
                    $"A database error occurred while processing {entityContext} ({ex.ErrorCode}).", ex)
        };
    }

    private static string BuildDuplicateKeyMessage(string rawMessage, string entityContext)
    {
        if (rawMessage.Contains("uq_medicines_code", StringComparison.OrdinalIgnoreCase))
        {
            return "A medicine with this Medicine Code already exists. Enter a unique code.";
        }

        if (rawMessage.Contains("uq_medicines_barcode", StringComparison.OrdinalIgnoreCase))
        {
            return "A medicine with this Barcode already exists. Enter a unique barcode or leave it blank.";
        }

        if (rawMessage.Contains("uq_medicines_identity", StringComparison.OrdinalIgnoreCase))
        {
            return "A medicine with the same Generic Name, Brand Name, Dosage Strength, Dosage Form, and Unit of Measure already exists.";
        }

        if (rawMessage.Contains("uq_medicine_categories_name", StringComparison.OrdinalIgnoreCase))
        {
            return "A medicine category with this name already exists.";
        }

        return $"A duplicate record conflict occurred while saving {entityContext}.";
    }
}
