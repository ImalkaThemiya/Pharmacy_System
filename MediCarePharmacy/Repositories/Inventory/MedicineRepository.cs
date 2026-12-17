using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// MySQL implementation of <see cref="IMedicineRepository"/> using parameterized <see cref="MySqlConnector"/> queries.
/// Available sellable stock is always derived dynamically from unexpired active rows in <c>medicine_batches</c>.
/// </summary>
public sealed class MedicineRepository : IMedicineRepository
{
    private const string MedicineLookupSelectSql = """
        SELECT
            m.medicine_id,
            m.medicine_code,
            m.generic_name,
            m.brand_name,
            m.category_id,
            c.category_name,
            m.dosage_strength,
            m.dosage_form,
            m.unit_of_measure,
            m.reorder_level,
            m.requires_prescription,
            m.barcode,
            m.is_active,
            COALESCE(SUM(CASE
                WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
                ELSE 0
            END), 0) AS sellable_quantity
        FROM medicines m
        INNER JOIN medicine_categories c ON c.category_id = m.category_id
        LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
        """;

    private const string MedicineLookupGroupBySql = """
        GROUP BY
            m.medicine_id,
            m.medicine_code,
            m.generic_name,
            m.brand_name,
            m.category_id,
            c.category_name,
            m.dosage_strength,
            m.dosage_form,
            m.unit_of_measure,
            m.reorder_level,
            m.requires_prescription,
            m.barcode,
            m.is_active
        """;

    private readonly DatabaseConnection _databaseConnection;

    public MedicineRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<IReadOnlyList<MedicineLookupItem>> SearchAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        bool? isActiveFilter = true,
        CancellationToken cancellationToken = default)
    {
        string sql = $"""
            {MedicineLookupSelectSql}
            WHERE (@categoryId IS NULL OR m.category_id = @categoryId)
              AND (@isActive IS NULL OR m.is_active = @isActive)
              AND (
                  @searchPattern IS NULL
                  OR m.medicine_code LIKE @searchPattern
                  OR m.generic_name LIKE @searchPattern
                  OR m.brand_name LIKE @searchPattern
                  OR m.barcode LIKE @searchPattern
                  OR c.category_name LIKE @searchPattern
              )
            {MedicineLookupGroupBySql}
            ORDER BY m.medicine_code ASC;
            """;

        string? trimmedSearch = string.IsNullOrWhiteSpace(searchTerm) ? null : $"%{searchTerm.Trim()}%";

        List<MedicineLookupItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryId", categoryId.HasValue ? categoryId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@isActive", isActiveFilter.HasValue ? (isActiveFilter.Value ? 1 : 0) : DBNull.Value);
        command.Parameters.AddWithValue("@searchPattern", trimmedSearch is null ? DBNull.Value : trimmedSearch);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(MapLookupItem(reader));
        }

        return items;
    }

    public async Task<Medicine?> GetByIdAsync(uint medicineId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                medicine_id,
                medicine_code,
                category_id,
                generic_name,
                brand_name,
                dosage_strength,
                dosage_form,
                unit_of_measure,
                reorder_level,
                requires_prescription,
                barcode,
                is_active,
                created_at,
                updated_at
            FROM medicines
            WHERE medicine_id = @medicineId
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineId", medicineId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? MapMedicine(reader)
            : null;
    }

    public async Task<MedicineLookupItem?> GetLookupByIdAsync(uint medicineId, CancellationToken cancellationToken = default)
    {
        string sql = $"""
            {MedicineLookupSelectSql}
            WHERE m.medicine_id = @medicineId
            {MedicineLookupGroupBySql}
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineId", medicineId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? MapLookupItem(reader)
            : null;
    }

    public async Task<MedicineLookupItem?> GetLookupByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }

        string sql = $"""
            {MedicineLookupSelectSql}
            WHERE m.barcode = @barcode
              AND m.is_active = 1
            {MedicineLookupGroupBySql}
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@barcode", barcode.Trim());

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? MapLookupItem(reader)
            : null;
    }

    public async Task<MedicineLookupItem?> GetLookupByCodeAsync(string medicineCode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(medicineCode))
        {
            return null;
        }

        string sql = $"""
            {MedicineLookupSelectSql}
            WHERE LOWER(m.medicine_code) = LOWER(@medicineCode)
              AND m.is_active = 1
            {MedicineLookupGroupBySql}
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineCode", medicineCode.Trim());

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? MapLookupItem(reader)
            : null;
    }

    public async Task<bool> ExistsByCodeAsync(
        string medicineCode,
        uint? excludeMedicineId = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 1
            FROM medicines
            WHERE LOWER(medicine_code) = LOWER(@medicineCode)
              AND (@excludeMedicineId IS NULL OR medicine_id <> @excludeMedicineId)
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineCode", medicineCode.Trim());
        command.Parameters.AddWithValue("@excludeMedicineId", excludeMedicineId.HasValue ? excludeMedicineId.Value : DBNull.Value);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<bool> ExistsByBarcodeAsync(
        string barcode,
        uint? excludeMedicineId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return false;
        }

        const string sql = """
            SELECT 1
            FROM medicines
            WHERE barcode = @barcode
              AND (@excludeMedicineId IS NULL OR medicine_id <> @excludeMedicineId)
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@barcode", barcode.Trim());
        command.Parameters.AddWithValue("@excludeMedicineId", excludeMedicineId.HasValue ? excludeMedicineId.Value : DBNull.Value);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<bool> ExistsByIdentityAsync(
        string genericName,
        string brandName,
        string dosageStrength,
        string dosageForm,
        string unitOfMeasure,
        uint? excludeMedicineId = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 1
            FROM medicines
            WHERE LOWER(generic_name) = LOWER(@genericName)
              AND LOWER(brand_name) = LOWER(@brandName)
              AND LOWER(dosage_strength) = LOWER(@dosageStrength)
              AND LOWER(dosage_form) = LOWER(@dosageForm)
              AND LOWER(unit_of_measure) = LOWER(@unitOfMeasure)
              AND (@excludeMedicineId IS NULL OR medicine_id <> @excludeMedicineId)
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@genericName", genericName.Trim());
        command.Parameters.AddWithValue("@brandName", brandName.Trim());
        command.Parameters.AddWithValue("@dosageStrength", dosageStrength.Trim());
        command.Parameters.AddWithValue("@dosageForm", dosageForm.Trim());
        command.Parameters.AddWithValue("@unitOfMeasure", unitOfMeasure.Trim());
        command.Parameters.AddWithValue("@excludeMedicineId", excludeMedicineId.HasValue ? excludeMedicineId.Value : DBNull.Value);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<uint> CreateAsync(Medicine medicine, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(medicine);

        const string sql = """
            INSERT INTO medicines (
                medicine_code,
                category_id,
                generic_name,
                brand_name,
                dosage_strength,
                dosage_form,
                unit_of_measure,
                reorder_level,
                requires_prescription,
                barcode,
                is_active
            )
            VALUES (
                @medicineCode,
                @categoryId,
                @genericName,
                @brandName,
                @dosageStrength,
                @dosageForm,
                @unitOfMeasure,
                @reorderLevel,
                @requiresPrescription,
                @barcode,
                @isActive
            );
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        BindMedicineParameters(command, medicine);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return checked((uint)command.LastInsertedId);
    }

    public async Task UpdateAsync(Medicine medicine, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(medicine);

        const string sql = """
            UPDATE medicines
            SET medicine_code = @medicineCode,
                category_id = @categoryId,
                generic_name = @genericName,
                brand_name = @brandName,
                dosage_strength = @dosageStrength,
                dosage_form = @dosageForm,
                unit_of_measure = @unitOfMeasure,
                reorder_level = @reorderLevel,
                requires_prescription = @requiresPrescription,
                barcode = @barcode
            WHERE medicine_id = @medicineId;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineId", medicine.MedicineId);
        BindMedicineParameters(command, medicine);

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0)
        {
            throw new InvalidOperationException($"Medicine (ID {medicine.MedicineId}) was not found.");
        }
    }

    public async Task SetActiveStatusAsync(uint medicineId, bool isActive, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE medicines
            SET is_active = @isActive
            WHERE medicine_id = @medicineId;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineId", medicineId);
        command.Parameters.AddWithValue("@isActive", isActive ? 1 : 0);

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0)
        {
            throw new InvalidOperationException($"Medicine (ID {medicineId}) was not found.");
        }
    }

    private static void BindMedicineParameters(MySqlCommand command, Medicine medicine)
    {
        command.Parameters.AddWithValue("@medicineCode", medicine.MedicineCode.Trim());
        command.Parameters.AddWithValue("@categoryId", medicine.CategoryId);
        command.Parameters.AddWithValue("@genericName", medicine.GenericName.Trim());
        command.Parameters.AddWithValue("@brandName", medicine.BrandName.Trim());
        command.Parameters.AddWithValue("@dosageStrength", medicine.DosageStrength.Trim());
        command.Parameters.AddWithValue("@dosageForm", medicine.DosageForm.Trim());
        command.Parameters.AddWithValue("@unitOfMeasure", medicine.UnitOfMeasure.Trim());
        command.Parameters.AddWithValue("@reorderLevel", medicine.ReorderLevel);
        command.Parameters.AddWithValue("@requiresPrescription", medicine.RequiresPrescription ? 1 : 0);
        command.Parameters.AddWithValue("@barcode", string.IsNullOrWhiteSpace(medicine.Barcode) ? DBNull.Value : medicine.Barcode.Trim());
        command.Parameters.AddWithValue("@isActive", medicine.IsActive ? 1 : 0);
    }

    private static Medicine MapMedicine(MySqlDataReader reader)
    {
        int barcodeOrdinal = reader.GetOrdinal("barcode");
        return new Medicine
        {
            MedicineId = reader.GetUInt32("medicine_id"),
            MedicineCode = reader.GetString("medicine_code"),
            CategoryId = reader.GetUInt32("category_id"),
            GenericName = reader.GetString("generic_name"),
            BrandName = reader.GetString("brand_name"),
            DosageStrength = reader.GetString("dosage_strength"),
            DosageForm = reader.GetString("dosage_form"),
            UnitOfMeasure = reader.GetString("unit_of_measure"),
            ReorderLevel = reader.GetUInt32("reorder_level"),
            RequiresPrescription = reader.GetBoolean("requires_prescription"),
            Barcode = reader.IsDBNull(barcodeOrdinal) ? null : reader.GetString(barcodeOrdinal),
            IsActive = reader.GetBoolean("is_active"),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }

    private static MedicineLookupItem MapLookupItem(MySqlDataReader reader)
    {
        int barcodeOrdinal = reader.GetOrdinal("barcode");
        return new MedicineLookupItem(
            MedicineId: reader.GetUInt32("medicine_id"),
            MedicineCode: reader.GetString("medicine_code"),
            GenericName: reader.GetString("generic_name"),
            BrandName: reader.GetString("brand_name"),
            CategoryId: reader.GetUInt32("category_id"),
            CategoryName: reader.GetString("category_name"),
            DosageStrength: reader.GetString("dosage_strength"),
            DosageForm: reader.GetString("dosage_form"),
            UnitOfMeasure: reader.GetString("unit_of_measure"),
            ReorderLevel: reader.GetUInt32("reorder_level"),
            RequiresPrescription: reader.GetBoolean("requires_prescription"),
            Barcode: reader.IsDBNull(barcodeOrdinal) ? null : reader.GetString(barcodeOrdinal),
            SellableQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_quantity"))),
            IsActive: reader.GetBoolean("is_active"));
    }
}
