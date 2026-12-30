using System.Data;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Relations;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Services.DataCatalog;

/// <summary>
/// Stores global relationships in SQL Server and materializes them into a real
/// table in the application's database. Because each endpoint can use a
/// different connection, relations may span two or more SQL Server databases.
/// </summary>
public sealed class GlobalRelationService
{
    private const string ProtectorPurpose = "MIS.KPI.DatabaseConnectionString.v1";

    private readonly AppDbContext _db;
    private readonly IDataProtector _protector;
    private readonly IConfiguration _configuration;

    public GlobalRelationService(
        AppDbContext db,
        IDataProtectionProvider protectionProvider,
        IConfiguration configuration)
    {
        _db = db;
        _protector = protectionProvider.CreateProtector(ProtectorPurpose);
        _configuration = configuration;
    }

    public async Task<List<DatabaseConnectionEntity>> ListConnectionsAsync()
    {
        return await _db.DatabaseConnections
            .AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();
    }

    public async Task AddConnectionAsync(DatabaseConnectionCreateViewModel model)
    {
        if (!IsSqlServerConnection(model.ConnectionString))
            throw new InvalidOperationException("Only SQL Server connection strings are supported.");

        await using var connection = new SqlConnection(model.ConnectionString);
        await connection.OpenAsync();

        var duplicate = await _db.DatabaseConnections
            .AnyAsync(x => x.Name == model.Name);

        if (duplicate)
            throw new InvalidOperationException("A database connection with this name already exists.");

        _db.DatabaseConnections.Add(new DatabaseConnectionEntity
        {
            Name = model.Name.Trim(),
            Provider = "SqlServer",
            ProtectedConnectionString = _protector.Protect(model.ConnectionString),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
    }

    /// <summary>
    /// Makes sure the application's own database is available as a relation connection
    /// ("MIS Local Database") and returns its id. Used by the automatic linking after imports.
    /// </summary>
    public async Task<int> EnsureLocalConnectionAsync()
    {
        const string localName = "MIS Local Database";

        var existing = await _db.DatabaseConnections.FirstOrDefaultAsync(x => x.Name == localName);
        if (existing is not null)
        {
            if (!existing.IsActive)
            {
                existing.IsActive = true;
                existing.UpdatedAtUtc = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            }
            return existing.Id;
        }

        var entity = new DatabaseConnectionEntity
        {
            Name = localName,
            Provider = "SqlServer",
            ProtectedConnectionString = _protector.Protect(GetDefaultConnectionString()),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        _db.DatabaseConnections.Add(entity);
        await _db.SaveChangesAsync();
        return entity.Id;
    }

    public async Task RemoveConnectionAsync(int id)
    {
        var connection = await _db.DatabaseConnections.FindAsync(id);
        if (connection is null)
            return;

        var inUse = await _db.GlobalRelationEndpoints.AnyAsync(x => x.DatabaseConnectionId == id);
        if (inUse)
            throw new InvalidOperationException("This database connection is used by a global relation. Delete the relation first.");

        _db.DatabaseConnections.Remove(connection);
        await _db.SaveChangesAsync();
    }

    public async Task<List<GlobalRelationListItem>> ListRelationsAsync()
    {
        return await _db.GlobalRelations
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new GlobalRelationListItem
            {
                Id = x.Id,
                Name = x.Name,
                GlobalTableName = x.GlobalTableName,
                CreatedBy = x.CreatedBy,
                UpdatedAtUtc = x.UpdatedAtUtc,
                EndpointCount = x.Endpoints.Count
            })
            .ToListAsync();
    }

    public async Task<GlobalRelationEntity?> GetRelationAsync(int id)
    {
        return await _db.GlobalRelations
            .Include(x => x.Endpoints)
            .ThenInclude(x => x.DatabaseConnection)
            .FirstOrDefaultAsync(x => x.Id == id);
    }

    public async Task<int> CreateRelationAsync(
        RelationCreateViewModel model,
        string currentUser)
    {
        ValidateRelation(model);

        var connectionIds = model.Endpoints
            .Select(x => x.DatabaseConnectionId)
            .Distinct()
            .ToList();

        var connections = await _db.DatabaseConnections
            .Where(x => connectionIds.Contains(x.Id) && x.IsActive)
            .ToDictionaryAsync(x => x.Id);

        if (connections.Count != connectionIds.Count)
            throw new InvalidOperationException("One or more selected database connections are invalid.");

        var tableName = BuildGlobalTableName(model.Name);

        if (await _db.GlobalRelations.AnyAsync(x => x.Name == model.Name.Trim()))
            throw new InvalidOperationException("A global relation with this name already exists.");

        if (await _db.GlobalRelations.AnyAsync(x => x.GlobalTableName == tableName))
            throw new InvalidOperationException("The generated global table name already exists.");

        var materialized = await MaterializeAsync(
            tableName,
            model.Endpoints,
            connections);

        var relation = new GlobalRelationEntity
        {
            Name = model.Name.Trim(),
            GlobalTableName = tableName,
            CreatedBy = currentUser,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        for (var index = 0; index < model.Endpoints.Count; index++)
        {
            var endpoint = model.Endpoints[index];
            relation.Endpoints.Add(new GlobalRelationEndpointEntity
            {
                DatabaseConnectionId = endpoint.DatabaseConnectionId,
                Alias = endpoint.Alias.Trim(),
                SchemaName = endpoint.SchemaName.Trim(),
                TableName = endpoint.TableName.Trim(),
                KeyColumn = endpoint.KeyColumn.Trim(),
                DisplayOrder = index + 1
            });
        }

        _db.GlobalRelations.Add(relation);
        _db.DynamicTables.Add(new DynamicTableCatalogEntity
        {
            SheetName = model.Name.Trim(),
            TableName = tableName,
            ColumnsCsv = string.Join(",", materialized.Columns),
            RowCount = materialized.RowCount,
            ImportedAtUtc = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        return relation.Id;
    }

    public async Task RefreshRelationAsync(int id)
    {
        var relation = await GetRelationAsync(id)
            ?? throw new InvalidOperationException("The selected global relation was not found.");

        var endpoints = relation.Endpoints
            .OrderBy(x => x.DisplayOrder)
            .ToList();

        var connectionIds = endpoints.Select(x => x.DatabaseConnectionId).Distinct().ToList();
        var connections = await _db.DatabaseConnections
            .Where(x => connectionIds.Contains(x.Id) && x.IsActive)
            .ToDictionaryAsync(x => x.Id);

        var inputs = endpoints.Select(x => new RelationEndpointInputModel
        {
            DatabaseConnectionId = x.DatabaseConnectionId,
            Alias = x.Alias,
            SchemaName = x.SchemaName,
            TableName = x.TableName,
            KeyColumn = x.KeyColumn
        }).ToList();

        var materialized = await MaterializeAsync(relation.GlobalTableName, inputs, connections);

        var catalog = await _db.DynamicTables
            .FirstOrDefaultAsync(x => x.TableName == relation.GlobalTableName);

        if (catalog is null)
        {
            _db.DynamicTables.Add(new DynamicTableCatalogEntity
            {
                SheetName = relation.Name,
                TableName = relation.GlobalTableName,
                ColumnsCsv = string.Join(",", materialized.Columns),
                RowCount = materialized.RowCount,
                ImportedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            catalog.SheetName = relation.Name;
            catalog.ColumnsCsv = string.Join(",", materialized.Columns);
            catalog.RowCount = materialized.RowCount;
            catalog.ImportedAtUtc = DateTime.UtcNow;
        }

        relation.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task DeleteRelationAsync(int id)
    {
        var relation = await _db.GlobalRelations
            .Include(x => x.Endpoints)
            .FirstOrDefaultAsync(x => x.Id == id);

        if (relation is null)
            return;

        await DropGlobalTableAsync(relation.GlobalTableName);

        var catalog = await _db.DynamicTables
            .FirstOrDefaultAsync(x => x.TableName == relation.GlobalTableName);

        if (catalog is not null)
            _db.DynamicTables.Remove(catalog);

        _db.GlobalRelations.Remove(relation);
        await _db.SaveChangesAsync();
    }

    public async Task<List<string>> ListTablesAsync(int connectionId)
    {
        var connection = await GetConnectionAsync(connectionId);
        await using var sql = new SqlConnection(Unprotect(connection));
        await sql.OpenAsync();

        const string query = """
            SELECT TABLE_SCHEMA, TABLE_NAME
            FROM INFORMATION_SCHEMA.TABLES
            WHERE TABLE_TYPE = 'BASE TABLE'
            ORDER BY TABLE_SCHEMA, TABLE_NAME;
            """;

        var result = new List<string>();
        await using var command = new SqlCommand(query, sql);
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
            result.Add($"{reader.GetString(0)}.{reader.GetString(1)}");

        return result;
    }

    public async Task<List<string>> ListColumnsAsync(
        int connectionId,
        string schemaName,
        string tableName)
    {
        var connection = await GetConnectionAsync(connectionId);
        await using var sql = new SqlConnection(Unprotect(connection));
        await sql.OpenAsync();

        const string query = """
            SELECT COLUMN_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = @schema
              AND TABLE_NAME = @table
            ORDER BY ORDINAL_POSITION;
            """;

        var result = new List<string>();
        await using var command = new SqlCommand(query, sql);
        command.Parameters.AddWithValue("@schema", schemaName);
        command.Parameters.AddWithValue("@table", tableName);

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));

        return result;
    }

    private async Task<DatabaseConnectionEntity> GetConnectionAsync(int id)
    {
        return await _db.DatabaseConnections
                   .FirstOrDefaultAsync(x => x.Id == id && x.IsActive)
               ?? throw new InvalidOperationException("The selected database connection was not found.");
    }

    private async Task<MaterializedRelation> MaterializeAsync(
        string globalTableName,
        IReadOnlyList<RelationEndpointInputModel> endpoints,
        IReadOnlyDictionary<int, DatabaseConnectionEntity> connections)
    {
        var sourceTables = new List<SourceTable>();

        foreach (var endpoint in endpoints)
        {
            var connection = connections[endpoint.DatabaseConnectionId];
            var source = await LoadSourceTableAsync(connection, endpoint);
            sourceTables.Add(source);
        }

        var outputColumns = BuildOutputColumns(sourceTables);
        var joinedRows = JoinSourceTables(sourceTables);

        await using var targetConnection = new SqlConnection(GetDefaultConnectionString());
        await targetConnection.OpenAsync();

        await DropTableIfExistsAsync(targetConnection, globalTableName);
        await CreateGlobalTableAsync(targetConnection, globalTableName, outputColumns);

        foreach (var row in joinedRows)
        {
            await InsertGlobalRowAsync(
                targetConnection,
                globalTableName,
                outputColumns,
                row);
        }

        return new MaterializedRelation(outputColumns, joinedRows.Count);
    }

    private async Task<SourceTable> LoadSourceTableAsync(
        DatabaseConnectionEntity connection,
        RelationEndpointInputModel endpoint)
    {
        await using var sql = new SqlConnection(Unprotect(connection));
        await sql.OpenAsync();

        var schema = CleanIdentifier(endpoint.SchemaName);
        var table = CleanIdentifier(endpoint.TableName);
        var key = CleanIdentifier(endpoint.KeyColumn);

        var columns = await GetSourceColumnsAsync(sql, schema, table);
        if (columns.Count == 0)
            throw new InvalidOperationException($"Table {schema}.{table} was not found in connection '{connection.Name}'.");

        if (!columns.Contains(key, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Key column '{key}' was not found in {schema}.{table}.");

        var selectColumns = string.Join(", ", columns.Select(QuoteIdentifier));
        var query = $"SELECT {selectColumns} FROM {QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";

        var rows = new List<Dictionary<string, string>>(capacity: 1024);
        await using var command = new SqlCommand(query, sql);
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess);

        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < columns.Count; index++)
            {
                row[columns[index]] = reader.IsDBNull(index)
                    ? ""
                    : Convert.ToString(reader.GetValue(index)) ?? "";
            }

            rows.Add(row);
        }

        return new SourceTable(
            endpoint.Alias.Trim(),
            connection.Name,
            schema,
            table,
            key,
            columns,
            rows);
    }

    private static async Task<List<string>> GetSourceColumnsAsync(
        SqlConnection connection,
        string schema,
        string table)
    {
        const string query = """
            SELECT COLUMN_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = @schema
              AND TABLE_NAME = @table
            ORDER BY ORDINAL_POSITION;
            """;

        var columns = new List<string>();
        await using var command = new SqlCommand(query, connection);
        command.Parameters.AddWithValue("@schema", schema);
        command.Parameters.AddWithValue("@table", table);
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
            columns.Add(reader.GetString(0));

        return columns;
    }

    private static List<string> BuildOutputColumns(IReadOnlyList<SourceTable> sources) =>
        BuildOutputColumnMap(sources).Values.ToList();

    private static Dictionary<(string Alias, string Column), string> BuildOutputColumnMap(
        IReadOnlyList<SourceTable> sources)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var map = new Dictionary<(string Alias, string Column), string>();

        foreach (var source in sources)
        {
            foreach (var column in source.Columns)
            {
                var cleanAlias = Regex.Replace(source.Alias, "[^A-Za-z0-9_]", "_");
                var cleanColumn = Regex.Replace(column, "[^A-Za-z0-9_]", "_");
                var baseName = $"{cleanAlias}__{cleanColumn}";
                baseName = baseName.Length > 120 ? baseName[..120] : baseName;

                var candidate = baseName;
                var counter = 2;
                while (!used.Add(candidate))
                {
                    candidate = $"{baseName}_{counter}";
                    counter++;
                }

                map[(source.Alias, column)] = candidate;
            }
        }

        return map;
    }

    private static List<Dictionary<string, string>> JoinSourceTables(
        IReadOnlyList<SourceTable> sources)
    {
        var first = sources[0];
        var outputMap = BuildOutputColumnMap(sources);
        var matches = new List<Dictionary<string, string>>();

        var lookup = sources
            .Skip(1)
            .Select(source => new
            {
                Source = source,
                Lookup = source.Rows
                    .Where(row => row.TryGetValue(source.KeyColumn, out var value) && !string.IsNullOrWhiteSpace(value))
                    .GroupBy(row => row[source.KeyColumn], StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase)
            })
            .ToList();

        foreach (var baseRow in first.Rows)
        {
            baseRow.TryGetValue(first.KeyColumn, out var keyValue);
            var output = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var source in sources)
            {
                foreach (var column in source.Columns)
                    output[outputMap[(source.Alias, column)]] = "";
            }

            foreach (var column in first.Columns)
                output[outputMap[(first.Alias, column)]] = baseRow[column];

            foreach (var match in lookup)
            {
                if (string.IsNullOrWhiteSpace(keyValue) || !match.Lookup.TryGetValue(keyValue, out var matchedRow))
                    continue;

                foreach (var column in match.Source.Columns)
                    output[outputMap[(match.Source.Alias, column)]] = matchedRow[column];
            }

            matches.Add(output);
        }

        return matches;
    }

    private static async Task CreateGlobalTableAsync(
        SqlConnection connection,
        string tableName,
        IReadOnlyList<string> columns)
    {
        var definitions = string.Join(", ", columns.Select(x => $"{QuoteIdentifier(x)} NVARCHAR(MAX) NULL"));
        var sql = $"CREATE TABLE {QuoteIdentifier(tableName)} (RelationRowId INT IDENTITY(1,1) NOT NULL PRIMARY KEY, {definitions});";

        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task InsertGlobalRowAsync(
        SqlConnection connection,
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyDictionary<string, string> row)
    {
        if (columns.Count == 0)
            return;

        var columnSql = string.Join(", ", columns.Select(QuoteIdentifier));
        var parameters = string.Join(", ", columns.Select((_, index) => $"@p{index}"));
        var sql = $"INSERT INTO {QuoteIdentifier(tableName)} ({columnSql}) VALUES ({parameters})";

        await using var command = new SqlCommand(sql, connection);
        for (var index = 0; index < columns.Count; index++)
        {
            var value = row.TryGetValue(columns[index], out var raw) ? raw : "";
            command.Parameters.AddWithValue($"@p{index}", value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private async Task DropGlobalTableAsync(string tableName)
    {
        await using var connection = new SqlConnection(GetDefaultConnectionString());
        await connection.OpenAsync();
        await DropTableIfExistsAsync(connection, tableName);
    }

    private static async Task DropTableIfExistsAsync(SqlConnection connection, string tableName)
    {
        var sql = $"IF OBJECT_ID(N'{tableName.Replace("'", "''", StringComparison.Ordinal)}', N'U') IS NOT NULL DROP TABLE {QuoteIdentifier(tableName)}";
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private string Unprotect(DatabaseConnectionEntity connection)
    {
        try
        {
            return _protector.Unprotect(connection.ProtectedConnectionString);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"The stored connection '{connection.Name}' could not be decrypted. Check the application's Data Protection key storage.",
                exception);
        }
    }

    private string GetDefaultConnectionString() =>
        _configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("DefaultConnection is not configured.");

    private static void ValidateRelation(RelationCreateViewModel model)
    {
        if (model.Endpoints.Count < 2)
            throw new InvalidOperationException("A global relation must contain at least two database tables.");

        if (model.Endpoints.Select(x => x.Alias.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != model.Endpoints.Count)
            throw new InvalidOperationException("Every relation endpoint must have a unique alias.");

        foreach (var endpoint in model.Endpoints)
        {
            if (endpoint.DatabaseConnectionId <= 0 ||
                string.IsNullOrWhiteSpace(endpoint.TableName) ||
                string.IsNullOrWhiteSpace(endpoint.KeyColumn))
            {
                throw new InvalidOperationException("Every relation endpoint must specify a database, table and key column.");
            }
        }
    }

    private static bool IsSqlServerConnection(string connectionString)
    {
        try
        {
            _ = new SqlConnectionStringBuilder(connectionString);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildGlobalTableName(string name)
    {
        var clean = Regex.Replace(name.Trim(), "[^A-Za-z0-9_]", "_");
        clean = string.IsNullOrWhiteSpace(clean) ? "Relation" : clean;
        var prefix = "GlobalRel_";
        var maximumLength = 120 - prefix.Length;
        return prefix + (clean.Length > maximumLength ? clean[..maximumLength] : clean);
    }

    private static string CleanIdentifier(string value)
    {
        var clean = Regex.Replace(value.Trim(), "[^A-Za-z0-9_]", "_");
        return string.IsNullOrWhiteSpace(clean) ? throw new InvalidOperationException("A SQL identifier is required.") : clean;
    }

    private static string CleanAlias(string value) =>
        CleanIdentifier(value);

    private static string CleanColumn(string value) =>
        CleanIdentifier(value);

    private static string QuoteIdentifier(string value) =>
        $"[{value.Replace("]", "]]", StringComparison.Ordinal)}]";

    private sealed record SourceTable(
        string Alias,
        string ConnectionName,
        string SchemaName,
        string TableName,
        string KeyColumn,
        List<string> Columns,
        List<Dictionary<string, string>> Rows);

    private sealed record MaterializedRelation(
        IReadOnlyList<string> Columns,
        int RowCount);
}
