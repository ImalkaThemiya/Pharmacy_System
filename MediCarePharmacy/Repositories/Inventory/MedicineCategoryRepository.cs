using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// MySQL implementation of <see cref="IMedicineCategoryRepository"/> using <see cref="MySqlConnector"/>.
/// </summary>
public sealed class MedicineCategoryRepository : IMedicineCategoryRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public MedicineCategoryRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<IReadOnlyList<MedicineCategory>> GetAllAsync(
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT category_id, category_name, description, is_active, created_at, updated_at
            FROM medicine_categories
            WHERE (@includeInactive = 1 OR is_active = 1)
            ORDER BY category_name ASC;
            """;

        List<MedicineCategory> categories = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@includeInactive", includeInactive ? 1 : 0);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            categories.Add(MapCategory(reader));
        }

        return categories;
    }

    public async Task<IReadOnlyList<MedicineCategorySummaryItem>> SearchSummariesAsync(
        string? searchTerm = null,
        bool? isActiveFilter = true,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                c.category_id,
                c.category_name,
                c.description,
                c.is_active,
                COUNT(m.medicine_id) AS assigned_medicine_count,
                COALESCE(SUM(CASE WHEN m.is_active = 1 THEN 1 ELSE 0 END), 0) AS active_medicine_count,
                c.created_at,
                c.updated_at
            FROM medicine_categories c
            LEFT JOIN medicines m ON m.category_id = c.category_id
            WHERE (@isActive IS NULL OR c.is_active = @isActive)
              AND (
                  @searchPattern IS NULL
                  OR c.category_name LIKE @searchPattern
                  OR COALESCE(c.description, '') LIKE @searchPattern
              )
            GROUP BY
                c.category_id,
                c.category_name,
                c.description,
                c.is_active,
                c.created_at,
                c.updated_at
            ORDER BY c.category_name ASC;
            """;

        string? searchPattern = string.IsNullOrWhiteSpace(searchTerm) ? null : $"%{searchTerm.Trim()}%";
        List<MedicineCategorySummaryItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@isActive", isActiveFilter.HasValue ? (isActiveFilter.Value ? 1 : 0) : DBNull.Value);
        command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        int descriptionOrdinal = reader.GetOrdinal("description");
        int assignedCountOrdinal = reader.GetOrdinal("assigned_medicine_count");
        int activeCountOrdinal = reader.GetOrdinal("active_medicine_count");

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new MedicineCategorySummaryItem(
                CategoryId: reader.GetUInt32("category_id"),
                CategoryName: reader.GetString("category_name"),
                Description: reader.IsDBNull(descriptionOrdinal) ? null : reader.GetString(descriptionOrdinal),
                IsActive: reader.GetBoolean("is_active"),
                AssignedMedicineCount: Convert.ToInt32(reader.GetValue(assignedCountOrdinal)),
                ActiveMedicineCount: Convert.ToInt32(reader.GetValue(activeCountOrdinal)),
                CreatedAt: reader.GetDateTime("created_at"),
                UpdatedAt: reader.GetDateTime("updated_at")));
        }

        return items;
    }

    public async Task<MedicineCategory?> GetByIdAsync(uint categoryId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT category_id, category_name, description, is_active, created_at, updated_at
            FROM medicine_categories
            WHERE category_id = @categoryId
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryId", categoryId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? MapCategory(reader)
            : null;
    }

    public async Task<int> GetAssignedMedicineCountAsync(uint categoryId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT COUNT(*)
            FROM medicines
            WHERE category_id = @categoryId;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryId", categoryId);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result);
    }

    public async Task<bool> ExistsByNameAsync(
        string categoryName,
        uint? excludeCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 1
            FROM medicine_categories
            WHERE LOWER(category_name) = LOWER(@categoryName)
              AND (@excludeCategoryId IS NULL OR category_id <> @excludeCategoryId)
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryName", categoryName.Trim());
        command.Parameters.AddWithValue("@excludeCategoryId", excludeCategoryId.HasValue ? excludeCategoryId.Value : DBNull.Value);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<uint> CreateAsync(MedicineCategory category, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(category);

        const string sql = """
            INSERT INTO medicine_categories (category_name, description, is_active)
            VALUES (@categoryName, @description, @isActive);
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryName", category.CategoryName.Trim());
        command.Parameters.AddWithValue("@description", string.IsNullOrWhiteSpace(category.Description) ? DBNull.Value : category.Description.Trim());
        command.Parameters.AddWithValue("@isActive", category.IsActive ? 1 : 0);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return checked((uint)command.LastInsertedId);
    }

    public async Task UpdateAsync(MedicineCategory category, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(category);

        const string sql = """
            UPDATE medicine_categories
            SET category_name = @categoryName,
                description = @description,
                is_active = @isActive
            WHERE category_id = @categoryId;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryId", category.CategoryId);
        command.Parameters.AddWithValue("@categoryName", category.CategoryName.Trim());
        command.Parameters.AddWithValue("@description", string.IsNullOrWhiteSpace(category.Description) ? DBNull.Value : category.Description.Trim());
        command.Parameters.AddWithValue("@isActive", category.IsActive ? 1 : 0);

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0)
        {
            throw new InvalidOperationException($"Medicine category (ID {category.CategoryId}) was not found.");
        }
    }

    public async Task SetActiveStatusAsync(uint categoryId, bool isActive, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE medicine_categories
            SET is_active = @isActive
            WHERE category_id = @categoryId;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryId", categoryId);
        command.Parameters.AddWithValue("@isActive", isActive ? 1 : 0);

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0)
        {
            throw new InvalidOperationException($"Medicine category (ID {categoryId}) was not found.");
        }
    }

    public async Task DeleteAsync(uint categoryId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            DELETE FROM medicine_categories
            WHERE category_id = @categoryId;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryId", categoryId);

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0)
        {
            throw new InvalidOperationException($"Medicine category (ID {categoryId}) was not found.");
        }
    }

    private static MedicineCategory MapCategory(MySqlDataReader reader)
    {
        return new MedicineCategory
        {
            CategoryId = reader.GetUInt32("category_id"),
            CategoryName = reader.GetString("category_name"),
            Description = reader.IsDBNull(reader.GetOrdinal("description"))
                ? null
                : reader.GetString("description"),
            IsActive = reader.GetBoolean("is_active"),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }
}
