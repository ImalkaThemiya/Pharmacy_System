using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Sales;

/// <summary>
/// MySQL implementation of <see cref="ISaleRepository"/> using <see cref="MySqlConnector"/>
/// and parameterized queries against <c>sales</c>, <c>sale_items</c>, and <c>payments</c>.
/// All transactional writes accept external <see cref="MySqlConnection"/> and
/// <see cref="MySqlTransaction"/> instances owned by <see cref="SaleService"/> and never
/// write directly to <c>medicine_batches</c> or <c>stock_movements</c>.
/// </summary>
public sealed class SaleRepository : ISaleRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public SaleRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<bool> ExistsByInvoiceNumberAsync(
        string invoiceNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return false;
        }

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        const string sql = "SELECT 1 FROM sales WHERE invoice_number = @invoiceNumber LIMIT 1;";
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@invoiceNumber", invoiceNumber.Trim());

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return scalar is not null && scalar != DBNull.Value;
    }

    public async Task<bool> ExistsByInvoiceNumberAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string invoiceNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return false;
        }

        const string sql = "SELECT 1 FROM sales WHERE invoice_number = @invoiceNumber LIMIT 1;";
        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@invoiceNumber", invoiceNumber.Trim());

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return scalar is not null && scalar != DBNull.Value;
    }

    public async Task<uint> CreateSaleHeaderAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Sale sale,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(sale);

        const string sql = """
            INSERT INTO sales (
                invoice_number,
                cashier_user_id,
                customer_id,
                sale_date,
                subtotal_amount,
                discount_amount,
                total_amount,
                status,
                notes
            )
            VALUES (
                @invoiceNumber,
                @cashierUserId,
                @customerId,
                @saleDate,
                @subtotalAmount,
                @discountAmount,
                @totalAmount,
                @status,
                @notes
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@invoiceNumber", sale.InvoiceNumber.Trim());
        command.Parameters.AddWithValue("@cashierUserId", sale.CashierUserId);
        command.Parameters.AddWithValue("@customerId", sale.CustomerId.HasValue ? sale.CustomerId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@saleDate", sale.SaleDate == default ? DateTime.Now : sale.SaleDate);
        command.Parameters.AddWithValue("@subtotalAmount", sale.SubtotalAmount);
        command.Parameters.AddWithValue("@discountAmount", sale.DiscountAmount);
        command.Parameters.AddWithValue("@totalAmount", sale.TotalAmount);
        command.Parameters.AddWithValue("@status", sale.Status.ToDbValue());
        command.Parameters.AddWithValue("@notes", string.IsNullOrWhiteSpace(sale.Notes) ? DBNull.Value : sale.Notes.Trim());

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        uint saleId = checked((uint)command.LastInsertedId);
        if (saleId == 0)
        {
            throw new InvalidOperationException("Failed to retrieve generated sale identifier after insert.");
        }

        return saleId;
    }

    public async Task UpdateSaleHeaderTotalsAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint saleId,
        decimal subtotalAmount,
        decimal discountAmount,
        decimal totalAmount,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        const string sql = """
            UPDATE sales
            SET subtotal_amount = @subtotalAmount,
                discount_amount = @discountAmount,
                total_amount = @totalAmount
            WHERE sale_id = @saleId;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@subtotalAmount", subtotalAmount);
        command.Parameters.AddWithValue("@discountAmount", discountAmount);
        command.Parameters.AddWithValue("@totalAmount", totalAmount);
        command.Parameters.AddWithValue("@saleId", saleId);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected != 1)
        {
            throw new InvalidOperationException($"Failed to update final totals for sale ID {saleId}.");
        }
    }

    public async Task<uint> CreateSaleItemAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        SaleItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(item);

        const string sql = """
            INSERT INTO sale_items (
                sale_id,
                batch_id,
                quantity,
                unit_purchase_price,
                unit_selling_price,
                discount_amount,
                line_total
            )
            VALUES (
                @saleId,
                @batchId,
                @quantity,
                @unitPurchasePrice,
                @unitSellingPrice,
                @discountAmount,
                @lineTotal
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@saleId", item.SaleId);
        command.Parameters.AddWithValue("@batchId", item.BatchId);
        command.Parameters.AddWithValue("@quantity", item.Quantity);
        command.Parameters.AddWithValue("@unitPurchasePrice", item.UnitPurchasePrice);
        command.Parameters.AddWithValue("@unitSellingPrice", item.UnitSellingPrice);
        command.Parameters.AddWithValue("@discountAmount", item.DiscountAmount);
        command.Parameters.AddWithValue("@lineTotal", item.LineTotal);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        uint itemId = checked((uint)command.LastInsertedId);
        if (itemId == 0)
        {
            throw new InvalidOperationException("Failed to retrieve generated sale item identifier after insert.");
        }

        return itemId;
    }

    public async Task<uint> CreatePaymentAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Payment payment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(payment);

        const string sql = """
            INSERT INTO payments (
                sale_id,
                payment_method,
                amount_due,
                amount_paid,
                change_amount,
                reference_number,
                payment_status,
                payment_date,
                received_by_user_id
            )
            VALUES (
                @saleId,
                @paymentMethod,
                @amountDue,
                @amountPaid,
                @changeAmount,
                @referenceNumber,
                @paymentStatus,
                @paymentDate,
                @receivedByUserId
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@saleId", payment.SaleId);
        command.Parameters.AddWithValue("@paymentMethod", payment.PaymentMethod.ToDbValue());
        command.Parameters.AddWithValue("@amountDue", payment.AmountDue);
        command.Parameters.AddWithValue("@amountPaid", payment.AmountPaid);
        command.Parameters.AddWithValue("@changeAmount", payment.ChangeAmount);
        command.Parameters.AddWithValue("@referenceNumber", string.IsNullOrWhiteSpace(payment.ReferenceNumber) ? DBNull.Value : payment.ReferenceNumber.Trim());
        command.Parameters.AddWithValue("@paymentStatus", payment.PaymentStatus.ToDbValue());
        command.Parameters.AddWithValue("@paymentDate", payment.PaymentDate == default ? DateTime.Now : payment.PaymentDate);
        command.Parameters.AddWithValue("@receivedByUserId", payment.ReceivedByUserId);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        uint paymentId = checked((uint)command.LastInsertedId);
        if (paymentId == 0)
        {
            throw new InvalidOperationException("Failed to retrieve generated payment identifier after insert.");
        }

        return paymentId;
    }

    public async Task<Sale?> LockSaleForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint saleId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (saleId == 0)
        {
            return null;
        }

        const string sql = """
            SELECT
                sale_id, invoice_number, cashier_user_id, customer_id, sale_date,
                subtotal_amount, discount_amount, total_amount, status, notes, created_at, updated_at
            FROM sales
            WHERE sale_id = @saleId
            LIMIT 1
            FOR UPDATE;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@saleId", saleId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        int customerOrd = reader.GetOrdinal("customer_id");
        int notesOrd = reader.GetOrdinal("notes");

        return new Sale
        {
            SaleId = reader.GetUInt32("sale_id"),
            InvoiceNumber = reader.GetString("invoice_number"),
            CashierUserId = reader.GetUInt32("cashier_user_id"),
            CustomerId = reader.IsDBNull(customerOrd) ? null : reader.GetUInt32(customerOrd),
            SaleDate = reader.GetDateTime("sale_date"),
            SubtotalAmount = reader.GetDecimal("subtotal_amount"),
            DiscountAmount = reader.GetDecimal("discount_amount"),
            TotalAmount = reader.GetDecimal("total_amount"),
            Status = SalesEnumMapper.ParseSaleStatus(reader.GetString("status")),
            Notes = reader.IsDBNull(notesOrd) ? null : reader.GetString(notesOrd),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }

    public async Task<int> UpdateSaleStatusToVoidedAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint saleId,
        string? appendedNotes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        const string sql = """
            UPDATE sales
            SET status = 'VOIDED',
                notes = @notes
            WHERE sale_id = @saleId
              AND status = 'COMPLETED';
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@notes", string.IsNullOrWhiteSpace(appendedNotes) ? DBNull.Value : appendedNotes.Trim());
        command.Parameters.AddWithValue("@saleId", saleId);

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> UpdatePaymentsStatusToRefundedAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint saleId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        const string sql = """
            UPDATE payments
            SET payment_status = 'REFUNDED'
            WHERE sale_id = @saleId
              AND payment_status = 'PAID';
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@saleId", saleId);

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(
        SaleSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        SaleSearchCriteria eff = criteria ?? new SaleSearchCriteria();
        string? searchPattern = BuildLikePattern(eff.SearchTerm);

        const string sql = """
            SELECT
                s.sale_id,
                s.invoice_number,
                s.cashier_user_id,
                u.username AS cashier_username,
                u.full_name AS cashier_full_name,
                s.customer_id,
                c.full_name AS customer_name,
                s.sale_date,
                COALESCE(si_agg.line_count, 0) AS line_count,
                COALESCE(si_agg.total_units, 0) AS total_units,
                s.subtotal_amount,
                s.discount_amount,
                s.total_amount,
                s.status,
                COALESCE(pay_agg.methods_summary, '—') AS payment_methods_summary
            FROM sales s
            INNER JOIN users u ON u.user_id = s.cashier_user_id
            LEFT JOIN customers c ON c.customer_id = s.customer_id
            LEFT JOIN (
                SELECT sale_id, COUNT(*) AS line_count, COALESCE(SUM(quantity), 0) AS total_units
                FROM sale_items
                GROUP BY sale_id
            ) si_agg ON si_agg.sale_id = s.sale_id
            LEFT JOIN (
                SELECT sale_id, GROUP_CONCAT(DISTINCT payment_method ORDER BY payment_method SEPARATOR ', ') AS methods_summary
                FROM payments
                GROUP BY sale_id
            ) pay_agg ON pay_agg.sale_id = s.sale_id
            WHERE (@customerId IS NULL OR s.customer_id = @customerId)
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
              AND (@status IS NULL OR s.status = @status)
              AND (@fromDate IS NULL OR s.sale_date >= @fromDate)
              AND (@toDateExclusive IS NULL OR s.sale_date < @toDateExclusive)
              AND (@paymentMethod IS NULL OR EXISTS (
                    SELECT 1 FROM payments p_f
                    WHERE p_f.sale_id = s.sale_id AND p_f.payment_method = @paymentMethod
                  ))
              AND (
                    @searchPattern IS NULL
                    OR s.invoice_number LIKE @searchPattern ESCAPE '|'
                    OR COALESCE(c.full_name, 'Walk-In Customer') LIKE @searchPattern ESCAPE '|'
                    OR u.username LIKE @searchPattern ESCAPE '|'
                    OR u.full_name LIKE @searchPattern ESCAPE '|'
                  )
            ORDER BY s.sale_date DESC, s.sale_id DESC
            LIMIT 500;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddSearchParameters(command, eff, searchPattern);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<SaleListItem> rows = new();
        int customerIdOrd = reader.GetOrdinal("customer_id");
        int customerNameOrd = reader.GetOrdinal("customer_name");

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new SaleListItem(
                SaleId: reader.GetUInt32("sale_id"),
                InvoiceNumber: reader.GetString("invoice_number"),
                CashierUserId: reader.GetUInt32("cashier_user_id"),
                CashierUsername: reader.GetString("cashier_username"),
                CashierFullName: reader.GetString("cashier_full_name"),
                CustomerId: reader.IsDBNull(customerIdOrd) ? null : reader.GetUInt32(customerIdOrd),
                CustomerName: reader.IsDBNull(customerNameOrd) ? null : reader.GetString(customerNameOrd),
                SaleDate: reader.GetDateTime("sale_date"),
                LineCount: reader.GetInt32("line_count"),
                TotalUnits: reader.GetInt32("total_units"),
                SubtotalAmountLkr: reader.GetDecimal("subtotal_amount"),
                DiscountAmountLkr: reader.GetDecimal("discount_amount"),
                TotalAmountLkr: reader.GetDecimal("total_amount"),
                Status: SalesEnumMapper.ParseSaleStatus(reader.GetString("status")),
                PaymentMethodsSummary: FormatPaymentMethods(reader.GetString("payment_methods_summary"))));
        }

        return rows;
    }

    public async Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(
        SaleSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        SaleSearchCriteria eff = criteria ?? new SaleSearchCriteria();
        string? searchPattern = BuildLikePattern(eff.SearchTerm);

        const string sql = """
            SELECT
                COUNT(s.sale_id) AS total_count,
                COALESCE(SUM(CASE WHEN s.status = 'COMPLETED' THEN 1 ELSE 0 END), 0) AS completed_count,
                COALESCE(SUM(CASE WHEN s.status = 'VOIDED' THEN 1 ELSE 0 END), 0) AS voided_count,
                COALESCE(SUM(CASE WHEN s.status = 'COMPLETED' THEN s.total_amount ELSE 0.00 END), 0.00) AS total_completed_revenue
            FROM sales s
            INNER JOIN users u ON u.user_id = s.cashier_user_id
            LEFT JOIN customers c ON c.customer_id = s.customer_id
            WHERE (@customerId IS NULL OR s.customer_id = @customerId)
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
              AND (@status IS NULL OR s.status = @status)
              AND (@fromDate IS NULL OR s.sale_date >= @fromDate)
              AND (@toDateExclusive IS NULL OR s.sale_date < @toDateExclusive)
              AND (@paymentMethod IS NULL OR EXISTS (
                    SELECT 1 FROM payments p_f
                    WHERE p_f.sale_id = s.sale_id AND p_f.payment_method = @paymentMethod
                  ))
              AND (
                    @searchPattern IS NULL
                    OR s.invoice_number LIKE @searchPattern ESCAPE '|'
                    OR COALESCE(c.full_name, 'Walk-In Customer') LIKE @searchPattern ESCAPE '|'
                    OR u.username LIKE @searchPattern ESCAPE '|'
                    OR u.full_name LIKE @searchPattern ESCAPE '|'
                  );
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddSearchParameters(command, eff, searchPattern);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new SaleHistorySummaryDto(0, 0, 0, 0.00m);
        }

        return new SaleHistorySummaryDto(
            TotalSaleCount: reader.GetInt32("total_count"),
            CompletedSaleCount: reader.GetInt32("completed_count"),
            VoidedSaleCount: reader.GetInt32("voided_count"),
            TotalCompletedRevenueLkr: reader.GetDecimal("total_completed_revenue"));
    }

    public Task<SaleDetailsDto?> GetSaleDetailsByIdAsync(uint saleId, CancellationToken cancellationToken = default) =>
        saleId == 0
            ? Task.FromResult<SaleDetailsDto?>(null)
            : LoadSaleDetailsInternalAsync("s.sale_id = @key", "@key", saleId, cancellationToken);

    public Task<SaleDetailsDto?> GetSaleDetailsByInvoiceNumberAsync(string invoiceNumber, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(invoiceNumber)
            ? Task.FromResult<SaleDetailsDto?>(null)
            : LoadSaleDetailsInternalAsync("s.invoice_number = @key", "@key", invoiceNumber.Trim(), cancellationToken);

    public Task<IReadOnlyList<SaleListItem>> GetSalesByCustomerAsync(uint customerId, CancellationToken cancellationToken = default) =>
        SearchSalesAsync(new SaleSearchCriteria(CustomerId: customerId), cancellationToken);

    public Task<IReadOnlyList<SaleListItem>> GetSalesByCashierAsync(
        uint cashierUserId,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default) =>
        SearchSalesAsync(
            new SaleSearchCriteria(
                CashierUserId: cashierUserId,
                FromDate: fromDate?.ToDateTime(TimeOnly.MinValue),
                ToDate: toDate?.ToDateTime(TimeOnly.MinValue)),
            cancellationToken);

    public async Task<IReadOnlyList<SaleCustomerFilterItem>> GetFilterCustomersAsync(
        uint? scopedCashierUserId = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT DISTINCT
                c.customer_id,
                c.full_name,
                c.is_active
            FROM customers c
            WHERE (
                @scopedCashierUserId IS NULL
                AND (c.is_active = 1 OR EXISTS (SELECT 1 FROM sales s WHERE s.customer_id = c.customer_id))
            )
            OR (
                @scopedCashierUserId IS NOT NULL
                AND EXISTS (
                    SELECT 1 FROM sales s
                    WHERE s.customer_id = c.customer_id
                      AND s.cashier_user_id = @scopedCashierUserId
                )
            )
            ORDER BY c.full_name ASC, c.customer_id ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue(
            "@scopedCashierUserId",
            scopedCashierUserId.HasValue ? scopedCashierUserId.Value : DBNull.Value);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<SaleCustomerFilterItem> rows = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            uint id = reader.GetUInt32("customer_id");
            string name = reader.GetString("full_name");
            bool isActive = reader.GetBoolean("is_active");
            string display = isActive ? name : $"{name} (Inactive)";
            rows.Add(new SaleCustomerFilterItem(id, display));
        }

        return rows;
    }

    public async Task<IReadOnlyList<SaleCashierFilterItem>> GetFilterCashiersAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT DISTINCT
                u.user_id,
                u.username,
                u.full_name,
                u.is_active
            FROM users u
            INNER JOIN sales s ON s.cashier_user_id = u.user_id
            ORDER BY u.full_name ASC, u.username ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<SaleCashierFilterItem> rows = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            uint id = reader.GetUInt32("user_id");
            string username = reader.GetString("username");
            string fullName = reader.GetString("full_name");
            bool isActive = reader.GetBoolean("is_active");
            string label = string.IsNullOrWhiteSpace(fullName)
                ? username
                : $"{fullName} ({username})";
            if (!isActive)
            {
                label += " [Inactive]";
            }

            rows.Add(new SaleCashierFilterItem(id, label));
        }

        return rows;
    }

    private async Task<SaleDetailsDto?> LoadSaleDetailsInternalAsync(
        string wherePredicate,
        string paramName,
        object paramValue,
        CancellationToken cancellationToken)
    {
        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        string headerSql = $"""
            SELECT
                s.sale_id,
                s.invoice_number,
                s.cashier_user_id,
                u.username AS cashier_username,
                u.full_name AS cashier_full_name,
                s.customer_id,
                c.full_name AS customer_name,
                c.phone AS customer_phone,
                c.is_active AS customer_is_active,
                s.sale_date,
                s.subtotal_amount,
                s.discount_amount,
                s.total_amount,
                s.status,
                s.notes,
                s.created_at,
                s.updated_at
            FROM sales s
            INNER JOIN users u ON u.user_id = s.cashier_user_id
            LEFT JOIN customers c ON c.customer_id = s.customer_id
            WHERE {wherePredicate}
            LIMIT 1;
            """;

        uint saleId;
        string invoiceNumber;
        uint cashierUserId;
        string cashierUsername;
        string cashierFullName;
        uint? customerId;
        string? customerName;
        string? customerPhone;
        bool? customerIsActive;
        DateTime saleDate;
        decimal subtotal;
        decimal discount;
        decimal total;
        SaleStatus status;
        string? notes;
        DateTime createdAt;
        DateTime updatedAt;

        await using (MySqlCommand headerCmd = new(headerSql, connection))
        {
            headerCmd.Parameters.AddWithValue(paramName, paramValue);
            await using MySqlDataReader r = await headerCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await r.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            int custIdOrd = r.GetOrdinal("customer_id");
            int custNameOrd = r.GetOrdinal("customer_name");
            int custPhoneOrd = r.GetOrdinal("customer_phone");
            int custActiveOrd = r.GetOrdinal("customer_is_active");
            int notesOrd = r.GetOrdinal("notes");

            saleId = r.GetUInt32("sale_id");
            invoiceNumber = r.GetString("invoice_number");
            cashierUserId = r.GetUInt32("cashier_user_id");
            cashierUsername = r.GetString("cashier_username");
            cashierFullName = r.GetString("cashier_full_name");
            customerId = r.IsDBNull(custIdOrd) ? null : r.GetUInt32(custIdOrd);
            customerName = r.IsDBNull(custNameOrd) ? null : r.GetString(custNameOrd);
            customerPhone = r.IsDBNull(custPhoneOrd) ? null : r.GetString(custPhoneOrd);
            customerIsActive = r.IsDBNull(custActiveOrd) ? null : r.GetBoolean(custActiveOrd);
            saleDate = r.GetDateTime("sale_date");
            subtotal = r.GetDecimal("subtotal_amount");
            discount = r.GetDecimal("discount_amount");
            total = r.GetDecimal("total_amount");
            status = SalesEnumMapper.ParseSaleStatus(r.GetString("status"));
            notes = r.IsDBNull(notesOrd) ? null : r.GetString(notesOrd);
            createdAt = r.GetDateTime("created_at");
            updatedAt = r.GetDateTime("updated_at");
        }

        // Load sale_items joined via medicine_batches -> medicines (3NF)
        const string itemsSql = """
            SELECT
                si.sale_item_id,
                si.sale_id,
                si.batch_id,
                b.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.dosage_form,
                m.unit_of_measure,
                b.batch_number,
                b.expiry_date,
                si.quantity,
                si.unit_purchase_price,
                si.unit_selling_price,
                si.discount_amount,
                si.line_total,
                m.requires_prescription,
                m.is_active AS medicine_is_active
            FROM sale_items si
            INNER JOIN medicine_batches b ON b.batch_id = si.batch_id
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            WHERE si.sale_id = @saleId
            ORDER BY si.sale_item_id ASC;
            """;

        List<SaleLineDetailsDto> items = new();
        await using (MySqlCommand itemsCmd = new(itemsSql, connection))
        {
            itemsCmd.Parameters.AddWithValue("@saleId", saleId);
            await using MySqlDataReader r = await itemsCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                items.Add(new SaleLineDetailsDto(
                    SaleItemId: r.GetUInt32("sale_item_id"),
                    SaleId: r.GetUInt32("sale_id"),
                    BatchId: r.GetUInt32("batch_id"),
                    MedicineId: r.GetUInt32("medicine_id"),
                    MedicineCode: r.GetString("medicine_code"),
                    GenericName: r.GetString("generic_name"),
                    BrandName: r.GetString("brand_name"),
                    DosageStrength: r.GetString("dosage_strength"),
                    DosageForm: r.GetString("dosage_form"),
                    UnitOfMeasure: r.GetString("unit_of_measure"),
                    BatchNumber: r.GetString("batch_number"),
                    ExpiryDate: r.GetDateOnly("expiry_date"),
                    Quantity: r.GetInt32("quantity"),
                    UnitPurchasePriceLkr: r.GetDecimal("unit_purchase_price"),
                    UnitSellingPriceLkr: r.GetDecimal("unit_selling_price"),
                    DiscountAmountLkr: r.GetDecimal("discount_amount"),
                    LineTotalLkr: r.GetDecimal("line_total"),
                    RequiresPrescription: r.GetBoolean("requires_prescription"),
                    MedicineIsActive: r.GetBoolean("medicine_is_active")));
            }
        }

        // Load payments
        const string paymentsSql = """
            SELECT
                p.payment_id,
                p.sale_id,
                p.payment_method,
                p.amount_due,
                p.amount_paid,
                p.change_amount,
                p.reference_number,
                p.payment_status,
                p.payment_date,
                p.received_by_user_id,
                u.username AS received_by_username
            FROM payments p
            INNER JOIN users u ON u.user_id = p.received_by_user_id
            WHERE p.sale_id = @saleId
            ORDER BY p.payment_id ASC;
            """;

        List<SalePaymentDetailsDto> payments = new();
        await using (MySqlCommand payCmd = new(paymentsSql, connection))
        {
            payCmd.Parameters.AddWithValue("@saleId", saleId);
            await using MySqlDataReader r = await payCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            int refOrd = r.GetOrdinal("reference_number");
            while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                payments.Add(new SalePaymentDetailsDto(
                    PaymentId: r.GetUInt32("payment_id"),
                    SaleId: r.GetUInt32("sale_id"),
                    PaymentMethod: SalesEnumMapper.ParsePaymentMethod(r.GetString("payment_method")),
                    AmountDueLkr: r.GetDecimal("amount_due"),
                    AmountPaidLkr: r.GetDecimal("amount_paid"),
                    ChangeAmountLkr: r.GetDecimal("change_amount"),
                    ReferenceNumber: r.IsDBNull(refOrd) ? null : r.GetString(refOrd),
                    PaymentStatus: SalesEnumMapper.ParsePaymentStatus(r.GetString("payment_status")),
                    PaymentDate: r.GetDateTime("payment_date"),
                    ReceivedByUserId: r.GetUInt32("received_by_user_id"),
                    ReceivedByUsername: r.GetString("received_by_username")));
            }
        }

        return new SaleDetailsDto(
            SaleId: saleId,
            InvoiceNumber: invoiceNumber,
            CashierUserId: cashierUserId,
            CashierUsername: cashierUsername,
            CashierFullName: cashierFullName,
            CustomerId: customerId,
            CustomerName: customerName,
            CustomerPhone: customerPhone,
            CustomerIsActive: customerIsActive,
            SaleDate: saleDate,
            SubtotalAmountLkr: subtotal,
            DiscountAmountLkr: discount,
            TotalAmountLkr: total,
            Status: status,
            Notes: notes,
            CreatedAt: createdAt,
            UpdatedAt: updatedAt,
            Items: items,
            Payments: payments);
    }

    private static void AddSearchParameters(MySqlCommand command, SaleSearchCriteria criteria, string? searchPattern)
    {
        DateTime? fromDate = criteria.FromDate?.Date;
        DateTime? toDateExclusive = criteria.ToDate?.Date.AddDays(1);

        command.Parameters.AddWithValue("@customerId", criteria.CustomerId.HasValue ? criteria.CustomerId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@cashierUserId", criteria.CashierUserId.HasValue ? criteria.CashierUserId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@status", criteria.Status.HasValue ? criteria.Status.Value.ToDbValue() : DBNull.Value);
        command.Parameters.AddWithValue("@paymentMethod", criteria.PaymentMethod.HasValue ? criteria.PaymentMethod.Value.ToDbValue() : DBNull.Value);
        command.Parameters.AddWithValue("@fromDate", fromDate.HasValue ? fromDate.Value : DBNull.Value);
        command.Parameters.AddWithValue("@toDateExclusive", toDateExclusive.HasValue ? toDateExclusive.Value : DBNull.Value);
        command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);
    }

    private static string? BuildLikePattern(string? searchTerm)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return null;
        }

        string escaped = searchTerm.Trim()
            .Replace("|", "||", StringComparison.Ordinal)
            .Replace("%", "|%", StringComparison.Ordinal)
            .Replace("_", "|_", StringComparison.Ordinal);

        return $"%{escaped}%";
    }

    private static string FormatPaymentMethods(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "—")
        {
            return "—";
        }

        string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<string> labels = new(parts.Length);
        foreach (string part in parts)
        {
            labels.Add(SalesEnumMapper.TryParsePaymentMethod(part, out PaymentMethod m)
                ? m.ToDisplayLabel()
                : part);
        }

        return string.Join(", ", labels);
    }
}
