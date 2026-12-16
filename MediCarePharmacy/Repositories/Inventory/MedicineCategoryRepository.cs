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
