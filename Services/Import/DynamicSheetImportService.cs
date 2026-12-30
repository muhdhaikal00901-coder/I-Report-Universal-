using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Services.Import;

/// <summary>
/// Preserves the previous system's dynamic-sheet behavior: unknown Excel sheets become
/// real SQL Server tables and are registered in DynamicTables for browsing and charting.
/// </summary>
public sealed class DynamicSheetImportService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly WorkbookCatalogService _workbooks;
    private readonly ImportedRowTracker _rows;

    public DynamicSheetImportService(
        AppDbContext db,
        IConfiguration configuration,
        WorkbookCatalogService workbooks,
        ImportedRowTracker rows)
    {
        _db = db;
        _configuration = configuration;
        _workbooks = workbooks;
        _rows = rows;
    }

    public async Task StoreAsync(IXLWorksheet worksheet) =>
        await StoreAsync(worksheet, null);

    /// <summary>
    /// Stores a worksheet exactly as it appears in Excel. The optional prefix is
    /// used by the workbook snapshot so every sheet is retained independently
    /// from the legacy typed MIS tables.
    /// </summary>
    public async Task StoreAsync(IXLWorksheet worksheet, string? tablePrefix) =>
        await StoreAsync(worksheet, tablePrefix, null);

    /// <summary>
    /// Stores a worksheet exactly as it appears in Excel. <paramref name="excludedColumns"/>
    /// optionally drops columns (matched by header text, case-insensitive) that the
    /// user unchecked in the "Transform Data" step of the import preview dialog. If that
    /// would exclude every column, the exclusion is ignored so a sheet is never silently
    /// stored empty.
    /// </summary>
    public async Task StoreAsync(IXLWorksheet worksheet, string? tablePrefix, IReadOnlySet<string>? excludedColumns)
    {
        if (worksheet.Name.Equals("00_README", StringComparison.OrdinalIgnoreCase))
        {
            await StoreReadmeAsync(worksheet, tablePrefix);
            return;
        }

        var headerRowNumber = DetectHeaderRow(worksheet);
        var usedRange = worksheet.RangeUsed();
        if (usedRange is null)
            return;

        var firstColumn = usedRange.RangeAddress.FirstAddress.ColumnNumber;
        var lastColumn = usedRange.RangeAddress.LastAddress.ColumnNumber;
        var headerRow = worksheet.Row(headerRowNumber);

        var fullColumnIndexes = Enumerable.Range(firstColumn, lastColumn - firstColumn + 1).ToList();
        var headers = fullColumnIndexes
            .Select(column => headerRow.Cell(column).GetString().Trim())
            .ToList();

        if (headers.All(string.IsNullOrWhiteSpace))
            return;

        var columnIndexes = fullColumnIndexes;

        if (excludedColumns is { Count: > 0 })
        {
            var kept = fullColumnIndexes
                .Zip(headers, (index, header) => (Index: index, Header: header))
                .Where(pair => !excludedColumns.Contains(pair.Header))
                .ToList();

            // Never allow excluding every column - fall back to storing everything.
            if (kept.Count > 0 && kept.Count < fullColumnIndexes.Count)
            {
                columnIndexes = kept.Select(pair => pair.Index).ToList();
                headers = kept.Select(pair => pair.Header).ToList();
            }
        }

        // Empty headers are still retained as generated column names so no
        // Excel column silently disappears.
        var importedColumns = MakeUniqueColumnNames(headers);
        // Only the columns of this import are listed, so one that was renamed or
        // left out does not linger as an empty column.
        var columns = importedColumns.ToList();
        var tableName = BuildTableName(worksheet.Name, tablePrefix);
        var existing = await _db.DynamicTables
            .FirstOrDefaultAsync(x => x.TableName == tableName);

        await using var connection = new SqlConnection(GetConnectionString());
        await connection.OpenAsync();

        await EnsureTableAsync(connection, tableName, columns);

        // An Excel import represents the current workbook state. Replace the
        // previous rows for the same sheet instead of silently appending them.
        var clearSql = $"DELETE FROM {QuoteIdentifier(tableName)}";
        await using (var clearCommand = new SqlCommand(clearSql, connection))
        {
            await clearCommand.ExecuteNonQueryAsync();
        }

        var rows = worksheet.RowsUsed()
            .Where(row => row.RowNumber() > headerRowNumber)
            .Where(row => fullColumnIndexes
                .Any(column => !row.Cell(column).IsEmpty()))
            .ToList();

        foreach (var row in rows)
        {
            await InsertRowAsync(
                connection,
                tableName,
                importedColumns,
                row,
                columnIndexes);
        }

        if (existing is null)
        {
            _db.DynamicTables.Add(new DynamicTableCatalogEntity
            {
                SheetName = worksheet.Name,
                TableName = tableName,
                ColumnsCsv = string.Join(",", columns),
                RowCount = rows.Count,
                ImportedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            existing.RowCount = rows.Count;
            existing.ColumnsCsv = string.Join(",", columns);
            existing.SheetName = worksheet.Name;
            existing.ImportedAtUtc = DateTime.UtcNow;
        }
    }

    private static int DetectHeaderRow(IXLWorksheet worksheet)
    {
        var firstRowCells = worksheet.Row(1)
            .CellsUsed()
            .Count();

        var secondRowCells = worksheet.Row(2)
            .CellsUsed()
            .Count();

        // Some workbook sheets have a title in row 1 and the real column
        // headers in row 2. Detect that pattern so the title is not treated
        // as a database column.
        if (firstRowCells <= 1 && secondRowCells >= 2)
            return 2;

        return 1;
    }

    public Task<List<DynamicTableCatalogEntity>> ListAsync() =>
        _db.DynamicTables
            .OrderByDescending(x => x.ImportedAtUtc)
            .ToListAsync();



    public async Task DeleteAllAsync()
    {
        var relationTables = await _db.GlobalRelations
            .Select(x => x.GlobalTableName)
            .ToListAsync();

        var relationSet = new HashSet<string>(relationTables, StringComparer.OrdinalIgnoreCase);

        var tables = await _db.DynamicTables
            .Select(x => x.TableName)
            .ToListAsync();

        await using var connection = new SqlConnection(GetConnectionString());
        await connection.OpenAsync();

        foreach (var tableName in tables.Where(x => !relationSet.Contains(x)))
        {
            var sql = $"IF OBJECT_ID(N'{tableName}', N'U') IS NOT NULL DROP TABLE {QuoteIdentifier(tableName)}";
            await using var command = new SqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        var removable = _db.DynamicTables
            .Where(x => !relationSet.Contains(x.TableName));

        _db.DynamicTables.RemoveRange(removable);
        await _db.SaveChangesAsync();

        // Clean up the workbook/sheet catalog too. Without this, every
        // deleted sheet keeps showing up in the Self-Service Designer as a
        // phantom "0 rows" dataset that fails to load, and a later
        // re-import of the same file can look like a duplicate entry.
        await _workbooks.RemoveAllAsync(tables.Where(x => !relationSet.Contains(x)));
    }

    public async Task DeleteAsync(string tableName)
    {
        var metadata = await _db.DynamicTables
            .FirstOrDefaultAsync(x => x.TableName == tableName);

        if (metadata is null)
            throw new InvalidOperationException("The selected custom dataset was not found.");

        var isGlobalRelation = await _db.GlobalRelations
            .AnyAsync(x => x.GlobalTableName == metadata.TableName);

        if (isGlobalRelation)
            throw new InvalidOperationException(
                "This dataset is a global relation. Delete it from Database Relations instead.");

        await using var connection = new SqlConnection(GetConnectionString());
        await connection.OpenAsync();

        var sql = $"IF OBJECT_ID(N'{metadata.TableName}', N'U') IS NOT NULL DROP TABLE {QuoteIdentifier(metadata.TableName)}";
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();

        _db.DynamicTables.Remove(metadata);
        await _db.SaveChangesAsync();

        // See DeleteAllAsync: keep the workbook/sheet catalog in sync so
        // this sheet doesn't linger as a phantom "0 rows" dataset.
        await _workbooks.RemoveAsync(metadata.TableName);

        // The dashboards read typed rows as well as the raw sheet.
        await _rows.DeleteRowsAsync(metadata.TableName);
    }

    private async Task StoreReadmeAsync(IXLWorksheet worksheet, string? tablePrefix)
    {
        var tableName = BuildTableName(worksheet.Name, tablePrefix);
        var existing = await _db.DynamicTables.FirstOrDefaultAsync(x => x.TableName == tableName);

        await using var connection = new SqlConnection(GetConnectionString());
        await connection.OpenAsync();
        await EnsureTableAsync(connection, tableName, new[] { "line_no", "content" });

        await using (var clear = new SqlCommand($"DELETE FROM {QuoteIdentifier(tableName)}", connection))
            await clear.ExecuteNonQueryAsync();

        var rows = worksheet.RowsUsed()
            .Select(row => new { Row = row.RowNumber(), Content = string.Join(" ", row.CellsUsed().Select(c => ExcelText.Of(c).Trim()).Where(x => !string.IsNullOrWhiteSpace(x))) })
            .Where(x => !string.IsNullOrWhiteSpace(x.Content))
            .ToList();

        foreach (var item in rows)
        {
            var sql = $"INSERT INTO {QuoteIdentifier(tableName)} ([line_no], [content]) VALUES (@line, @content)";
            await using var cmd = new SqlCommand(sql, connection);
            cmd.Parameters.AddWithValue("@line", item.Row.ToString());
            cmd.Parameters.AddWithValue("@content", item.Content);
            await cmd.ExecuteNonQueryAsync();
        }

        if (existing is null)
        {
            _db.DynamicTables.Add(new DynamicTableCatalogEntity
            {
                SheetName = worksheet.Name,
                TableName = tableName,
                ColumnsCsv = "line_no,content",
                RowCount = rows.Count,
                ImportedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            existing.RowCount = rows.Count;
            existing.ColumnsCsv = "line_no,content";
            existing.ImportedAtUtc = DateTime.UtcNow;
        }
    }

    public Task<DatasetData> ReadAsync(string tableName) => ReadAsync(tableName, null);

    /// <summary>
    /// Reads a stored custom dataset. When <paramref name="rowLimit"/> is provided,
    /// only that many rows are read (used for lightweight previews, e.g. before
    /// deleting a dataset), rather than pulling the entire table.
    /// </summary>
    public async Task<DatasetData> ReadAsync(string tableName, int? rowLimit)
    {
        var metadata = await _db.DynamicTables
            .FirstOrDefaultAsync(x => x.TableName == tableName);

        if (metadata is null)
            throw new InvalidOperationException("The requested custom dataset was not found.");

        var columns = metadata.ColumnsCsv
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        var rows = new List<Dictionary<string, string>>();
        var topClause = rowLimit is > 0 ? $"TOP {rowLimit.Value} " : "";
        var sql = $"SELECT {topClause}* FROM {QuoteIdentifier(tableName)}";

        await using var connection = new SqlConnection(GetConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var column in columns)
            {
                var value = reader[column];
                row[column] = value == DBNull.Value ? "" : Convert.ToString(value) ?? "";
            }

            rows.Add(row);
        }

        return new DatasetData
        {
            Headers = columns,
            Rows = rows
        };
    }

    private async Task EnsureTableAsync(
        SqlConnection connection,
        string tableName,
        IReadOnlyList<string> columns)
    {
        var definitions = string.Join(", ", columns.Select(x =>
            $"{QuoteIdentifier(x)} NVARCHAR(MAX) NULL"));

        var createSql = $"IF OBJECT_ID(N'{tableName}', N'U') IS NULL " +
                        $"BEGIN CREATE TABLE {QuoteIdentifier(tableName)} " +
                        $"([__RowId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY, {definitions}); END";

        await using (var createCommand = new SqlCommand(createSql, connection))
        {
            await createCommand.ExecuteNonQueryAsync();
        }

        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const string columnSql = "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @table";

        await using (var columnCommand = new SqlCommand(columnSql, connection))
        {
            columnCommand.Parameters.AddWithValue("@table", tableName);
            await using var reader = await columnCommand.ExecuteReaderAsync();

            while (await reader.ReadAsync())
                existingColumns.Add(reader.GetString(0));
        }

        foreach (var column in columns.Where(x => !existingColumns.Contains(x)))
        {
            var alterSql = $"ALTER TABLE {QuoteIdentifier(tableName)} ADD {QuoteIdentifier(column)} NVARCHAR(MAX) NULL";

            await using var alterCommand = new SqlCommand(alterSql, connection);
            await alterCommand.ExecuteNonQueryAsync();
        }
    }

    private static async Task InsertRowAsync(
        SqlConnection connection,
        string tableName,
        IReadOnlyList<string> columns,
        IXLRow row,
        IReadOnlyList<int> columnIndexes)
    {
        var columnSql = string.Join(", ", columns.Select(QuoteIdentifier));
        var parameterSql = string.Join(", ", columns.Select((_, i) => $"@p{i}"));
        var sql = $"INSERT INTO {QuoteIdentifier(tableName)} ({columnSql}) VALUES ({parameterSql})";

        await using var command = new SqlCommand(sql, connection);

        for (var index = 0; index < columns.Count; index++)
        {
            command.Parameters.AddWithValue($"@p{index}", ExcelText.Of(row.Cell(columnIndexes[index])));
        }

        await command.ExecuteNonQueryAsync();
    }

    private string GetConnectionString() =>
        _configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("DefaultConnection is not configured.");

    private static string BuildTableName(string sheetName, string? tablePrefix = null)
    {
        var clean = Regex.Replace(sheetName.Trim(), "[^A-Za-z0-9_]", "_");
        clean = string.IsNullOrWhiteSpace(clean) ? "Sheet" : clean;

        var prefix = string.IsNullOrWhiteSpace(tablePrefix) ? "Dyn_" : tablePrefix;
        var maximumLength = 120 - prefix.Length;
        clean = clean.Length > maximumLength
            ? clean[..maximumLength]
            : clean;

        return prefix + clean;
    }

    private static List<string> MakeUniqueColumnNames(IReadOnlyList<string> headers)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var header in headers)
        {
            var clean = Regex.Replace(header, "[^A-Za-z0-9_]", "_");
            clean = string.IsNullOrWhiteSpace(clean) ? "Column" : clean;

            var candidate = clean;
            var counter = 2;

            while (!used.Add(candidate))
            {
                candidate = $"{clean}_{counter}";
                counter++;
            }

            result.Add(candidate);
        }

        return result;
    }

    private static string QuoteIdentifier(string value) =>
        $"[{value.Replace("]", "]]", StringComparison.Ordinal)}]";
}
