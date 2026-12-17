using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// MySQL implementation of <see cref="IStockMovementRepository"/> for the append-only <c>stock_movements</c> ledger.
/// </summary>
public sealed class StockMovementRepository : IStockMovementRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public StockMovementRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<ulong> InsertAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        StockMovement movement,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(movement);

        const string sql = """
            INSERT INTO stock_movements (
                batch_id,
                movement_type,
                quantity_change,
                quantity_before,
                quantity_after,
                reference_type,
                reference_id,
                performed_by_user_id,
                reason
            )
            VALUES (
                @batchId,
                @movementType,
                @quantityChange,
                @quantityBefore,
                @quantityAfter,
                @referenceType,
                @referenceId,
                @performedByUserId,
                @reason
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@batchId", movement.BatchId);
        command.Parameters.AddWithValue("@movementType", movement.MovementType.ToDbValue());
        command.Parameters.AddWithValue("@quantityChange", movement.QuantityChange);
        command.Parameters.AddWithValue("@quantityBefore", movement.QuantityBefore);
        command.Parameters.AddWithValue("@quantityAfter", movement.QuantityAfter);
        command.Parameters.AddWithValue("@referenceType", movement.ReferenceType.ToDbValue());
        command.Parameters.AddWithValue("@referenceId", movement.ReferenceId.HasValue ? movement.ReferenceId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@performedByUserId", movement.PerformedByUserId.HasValue ? movement.PerformedByUserId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@reason", string.IsNullOrWhiteSpace(movement.Reason) ? DBNull.Value : movement.Reason.Trim());

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return checked((ulong)command.LastInsertedId);
    }

    public async Task<IReadOnlyList<StockMovementHistoryItem>> GetHistoryAsync(
        uint? batchId = null,
        uint? medicineId = null,
        StockMovementType? movementType = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 1000);

        const string sql = """
            SELECT
                sm.movement_id,
                sm.batch_id,
                m.medicine_code,
                CONCAT(m.brand_name, ' (', m.generic_name, ' ', m.dosage_strength, ')') AS medicine_name,
                b.batch_number,
                sm.movement_type,
                sm.quantity_change,
                sm.quantity_before,
                sm.quantity_after,
                sm.reference_type,
                sm.reference_id,
                u.username AS performed_by_username,
                sm.reason,
                sm.movement_date
            FROM stock_movements sm
            INNER JOIN medicine_batches b ON b.batch_id = sm.batch_id
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            LEFT JOIN users u ON u.user_id = sm.performed_by_user_id
            WHERE (@batchId IS NULL OR sm.batch_id = @batchId)
              AND (@medicineId IS NULL OR b.medicine_id = @medicineId)
              AND (@movementType IS NULL OR sm.movement_type = @movementType)
              AND (@fromDate IS NULL OR sm.movement_date >= @fromDate)
              AND (@toDateExclusive IS NULL OR sm.movement_date < @toDateExclusive)
            ORDER BY sm.movement_date DESC, sm.movement_id DESC
            LIMIT @limit;
            """;

        DateTime? fromStart = fromDate?.Date;
        DateTime? toExclusive = toDate?.Date.AddDays(1);

        List<StockMovementHistoryItem> history = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@batchId", batchId.HasValue ? batchId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@medicineId", medicineId.HasValue ? medicineId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@movementType", movementType.HasValue ? movementType.Value.ToDbValue() : DBNull.Value);
        command.Parameters.AddWithValue("@fromDate", fromStart.HasValue ? fromStart.Value : DBNull.Value);
        command.Parameters.AddWithValue("@toDateExclusive", toExclusive.HasValue ? toExclusive.Value : DBNull.Value);
        command.Parameters.AddWithValue("@limit", clampedLimit);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        int referenceIdOrdinal = reader.GetOrdinal("reference_id");
        int usernameOrdinal = reader.GetOrdinal("performed_by_username");
        int reasonOrdinal = reader.GetOrdinal("reason");

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            history.Add(new StockMovementHistoryItem(
                MovementId: reader.GetUInt64("movement_id"),
                BatchId: reader.GetUInt32("batch_id"),
                MedicineCode: reader.GetString("medicine_code"),
                MedicineName: reader.GetString("medicine_name"),
                BatchNumber: reader.GetString("batch_number"),
                MovementType: StockMovementEnumMapper.ParseMovementType(reader.GetString("movement_type")),
                QuantityChange: reader.GetInt32("quantity_change"),
                QuantityBefore: reader.GetInt32("quantity_before"),
                QuantityAfter: reader.GetInt32("quantity_after"),
                ReferenceType: StockMovementEnumMapper.ParseReferenceType(reader.GetString("reference_type")),
                ReferenceId: reader.IsDBNull(referenceIdOrdinal) ? null : reader.GetUInt32(referenceIdOrdinal),
                PerformedByUsername: reader.IsDBNull(usernameOrdinal) ? null : reader.GetString(usernameOrdinal),
                Reason: reader.IsDBNull(reasonOrdinal) ? null : reader.GetString(reasonOrdinal),
                MovementDate: reader.GetDateTime("movement_date")));
        }

        return history;
    }

    public async Task<IReadOnlyList<StockReconciliationItem>> GetReconciliationAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                b.batch_id,
                m.medicine_code,
                b.batch_number,
                b.available_quantity AS batch_available_qty,
                COALESCE(SUM(sm.quantity_change), 0) AS ledger_net_qty,
                (b.available_quantity - COALESCE(SUM(sm.quantity_change), 0)) AS variance
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            LEFT JOIN stock_movements sm ON sm.batch_id = b.batch_id
            GROUP BY b.batch_id, m.medicine_code, b.batch_number, b.available_quantity
            ORDER BY ABS(variance) DESC, b.batch_id ASC;
            """;

        List<StockReconciliationItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        int ledgerOrdinal = reader.GetOrdinal("ledger_net_qty");
        int varianceOrdinal = reader.GetOrdinal("variance");

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new StockReconciliationItem(
                BatchId: reader.GetUInt32("batch_id"),
                MedicineCode: reader.GetString("medicine_code"),
                BatchNumber: reader.GetString("batch_number"),
                BatchAvailableQuantity: reader.GetInt32("batch_available_qty"),
                LedgerNetQuantity: Convert.ToInt32(reader.GetValue(ledgerOrdinal)),
                Variance: Convert.ToInt32(reader.GetValue(varianceOrdinal))));
        }

        return items;
    }
}
