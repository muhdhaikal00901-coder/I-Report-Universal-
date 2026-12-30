using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ClosedXML.Excel;
using MIS.KPI.Data;

namespace MIS.KPI.Services.Dashboards;

/// <summary>
/// Keeps the Excel workbook -> worksheet -> SQL table relationship used by
/// the self-service visual builder. The hierarchy is:
/// Database (Excel file) -> Dataset (Excel sheet) -> Variables (columns).
/// </summary>
public sealed class WorkbookCatalogService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;

    public WorkbookCatalogService(AppDbContext db, IConfiguration configuration)
    {
        _db = db;
        _configuration = configuration;
    }

    public async Task EnsureSchemaAsync()
    {
        await using var connection = new SqlConnection(ConnectionString());
        await connection.OpenAsync();
        const string sql = @"
IF OBJECT_ID(N'[dbo].[WorkbookSheetCatalog]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[WorkbookSheetCatalog]
    (
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [WorkbookName] NVARCHAR(260) NOT NULL,
        [SheetName] NVARCHAR(260) NOT NULL,
        [TableName] NVARCHAR(128) NOT NULL,
        [ImportedAtUtc] DATETIME2 NOT NULL,
        CONSTRAINT [UX_WorkbookSheetCatalog_TableName] UNIQUE ([TableName])
    );
END";
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();

        // Register the older Excel_ snapshot format as one workbook so existing
        // installations continue to work after this hierarchy is introduced.
        var legacyTables = await _db.DynamicTables
            .AsNoTracking()
            .Where(x => x.TableName.StartsWith("Excel_") && !x.TableName.StartsWith("Excel_MIS__"))
            .ToListAsync();

        foreach (var table in legacyTables)
        {
            await RegisterAsync("Imported workbook.xlsx", table.SheetName, table.TableName);
        }

        // Recover workbook/sheet registrations if the DynamicTables data exists
        // but WorkbookSheetCatalog was created later (for example after an
        // application upgrade). This guarantees that the UI can always build
        // the hierarchy: Excel file -> worksheet -> columns.
        var workbookTables = await _db.DynamicTables
            .AsNoTracking()
            .Where(x => x.TableName.StartsWith("Excel_MIS__"))
            .ToListAsync();

        foreach (var table in workbookTables)
        {
            var existing = await _db.Database
                .SqlQueryRaw<int>(
                    "SELECT COUNT(*) AS [Value] FROM [dbo].[WorkbookSheetCatalog] WHERE [TableName] = {0}",
                    table.TableName)
                .SingleAsync();

            if (existing == 0)
            {
                // The original filename is unknown here; a normal import
                // records it.
                var workbookName = "Imported workbook.xlsx";
                await RegisterAsync(workbookName, table.SheetName, table.TableName);
            }
        }

        // Self-heal orphaned catalog rows. A row can be visible with plain
        // SQL (e.g. SELECT * FROM WorkbookSheetCatalog) yet never show up
        // anywhere in the app if its TableName has no matching row in
        // DynamicTables (INNER JOIN drops it silently). This happens when a
        // backing table was dropped/renamed directly in SQL, or a re-import
        // changed the table name, without the catalog row being updated.
        // Removing the stale row here means every WorkbookSheetCatalog row
        // that remains is guaranteed to have a real, joinable DynamicTables
        // partner, so the UI and the raw SQL table can never disagree again.
        await using (var cleanupCommand = new SqlCommand(
            @"
DELETE c
FROM [dbo].[WorkbookSheetCatalog] c
WHERE NOT EXISTS (
    SELECT 1
    FROM [dbo].[DynamicTables] d
    WHERE LTRIM(RTRIM(d.TableName)) = LTRIM(RTRIM(c.TableName))
);",
            connection))
        {
            await cleanupCommand.ExecuteNonQueryAsync();
        }
    }

    public async Task RegisterAsync(string workbookName, string sheetName, string tableName)
    {
        if (string.IsNullOrWhiteSpace(workbookName) || string.IsNullOrWhiteSpace(sheetName))
            return;

        await using var connection = new SqlConnection(ConnectionString());
        await connection.OpenAsync();

        const string sql = @"
MERGE [dbo].[WorkbookSheetCatalog] AS target
USING (SELECT @workbook AS WorkbookName, @sheet AS SheetName, @table AS TableName) AS source
ON target.TableName = source.TableName
WHEN MATCHED THEN UPDATE SET
    WorkbookName = source.WorkbookName,
    SheetName = source.SheetName,
    ImportedAtUtc = @importedAt
WHEN NOT MATCHED THEN INSERT (WorkbookName, SheetName, TableName, ImportedAtUtc)
VALUES (source.WorkbookName, source.SheetName, source.TableName, @importedAt);";

        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@workbook", workbookName.Trim());
        command.Parameters.AddWithValue("@sheet", sheetName.Trim());
        command.Parameters.AddWithValue("@table", tableName.Trim());
        command.Parameters.AddWithValue("@importedAt", DateTime.UtcNow);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<List<WorkbookOption>> ListWorkbooksAsync()
    {
        await EnsureSchemaAsync();
        await using var connection = new SqlConnection(ConnectionString());
        await connection.OpenAsync();

        // COUNT(DISTINCT SheetName), not COUNT(*): the same sheet can be
        // backed by more than one physical table (see ListSheetsAsync), and
        // the dropdown should report the number of sheets a person will
        // actually see after de-duplication, not the raw row count.
        const string sql = @"
SELECT c.WorkbookName, COUNT(DISTINCT c.SheetName) AS SheetCount
FROM [dbo].[WorkbookSheetCatalog] c
INNER JOIN [dbo].[DynamicTables] d ON LTRIM(RTRIM(d.TableName)) = LTRIM(RTRIM(c.TableName))
GROUP BY c.WorkbookName
ORDER BY c.WorkbookName;";

        var result = new List<WorkbookOption>();
        await using (var command = new SqlCommand(sql, connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                result.Add(new WorkbookOption
                {
                    Name = reader.GetString(0),
                    SheetCount = reader.GetInt32(1)
                });
            }
        }

        // Also surface any .xlsx file sitting in the configured storage
        // folder that has never been through Import yet, so a file dropped
        // there by SharePoint sync / a manual copy shows up as a Database
        // option immediately instead of requiring an explicit import step
        // first. Sheet counts for these come straight from the workbook.
        var known = new HashSet<string>(result.Select(x => NormalizeFileKey(x.Name)));
        var storage = _configuration["ImportFiles:StoragePath"];

        if (!string.IsNullOrWhiteSpace(storage) && Directory.Exists(storage))
        {
            foreach (var file in Directory.EnumerateFiles(storage, "*.xlsx"))
            {
                var name = Path.GetFileName(file);
                if (!known.Add(NormalizeFileKey(name)))
                    continue;

                try
                {
                    using var excel = new XLWorkbook(file);
                    result.Add(new WorkbookOption
                    {
                        Name = name,
                        SheetCount = excel.Worksheets.Count()
                    });
                }
                catch
                {
                    // Skip files that can't be opened (locked, corrupt, etc.)
                    // instead of failing the whole dropdown.
                }
            }
        }

        return result
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Normalizes a workbook file name for fuzzy comparisons: strips the
    /// extension and any trailing duplicate-download suffix such as
    /// " (1)" or " - Copy", then keeps only letters/digits, lowercased.
    /// This lets the catalog keep matching the same physical workbook even
    /// when it was re-uploaded/re-downloaded under a slightly different name.
    /// </summary>
    private static string NormalizeFileKey(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName ?? "");
        name = Regex.Replace(name, @"\s*[\(\[]\s*\d+\s*[\)\]]\s*$", "");
        name = Regex.Replace(name, @"\s*-\s*copy$", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, "[^A-Za-z0-9]", "");
        return name.ToLowerInvariant();
    }

    public async Task<List<SheetOption>> ListSheetsAsync(string workbookName)
    {
        if (string.IsNullOrWhiteSpace(workbookName))
            return new List<SheetOption>();

        await EnsureSchemaAsync();

        var workbook = workbookName.Trim();

        // Whatever the SQL catalog already knows about this workbook, keyed
        // by sheet name. Sheets that were already imported keep their real
        // RowCount / TableName / ImportedAtUtc from here instead of being
        // recomputed, so an existing chart pointing at that table key never
        // breaks.
        var catalogByName = await LoadCatalogEntriesAsync(workbook);

        // The physical Excel file is the SOURCE OF TRUTH for "which
        // worksheets exist" - unlike the SQL catalog, it can never drift out
        // of sync with itself. Whenever the file can be located on disk,
        // every one of its worksheets is shown, whether or not it has been
        // imported yet. Selecting a not-yet-imported sheet triggers an
        // on-demand import the first time its data is requested (see
        // DataCatalogService.ReadAsync / TryImportSheetForKeyAsync below).
        var fileSheets = ReadSheetsFromFile(workbook);

        if (fileSheets.Count > 0)
        {
            return fileSheets
                .Select(sheet => catalogByName.TryGetValue(sheet.Name, out var known)
                    ? known
                    : sheet)
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // The workbook file could not be located on disk. Fall back to
        // whatever the SQL catalog still remembers about it.
        if (catalogByName.Count > 0)
        {
            return catalogByName.Values
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // Last resort: discover imported worksheet records directly from
        // DynamicTables by the naming convention ExcelImportService uses,
        // in case WorkbookSheetCatalog itself is stale/missing.
        var baseName = Path.GetFileNameWithoutExtension(workbook);
        var cleanBaseName = Regex.Replace(baseName, "[^A-Za-z0-9_]", "_");
        cleanBaseName = cleanBaseName.Length > 45 ? cleanBaseName[..45] : cleanBaseName;
        var prefix = "Excel_MIS__" + cleanBaseName + "__";

        var result = new List<SheetOption>();

        const string fallbackSql = @"
SELECT SheetName, TableName, [RowCount], ImportedAtUtc
FROM [dbo].[DynamicTables]
WHERE TableName LIKE @prefix
ORDER BY SheetName;";

        try
        {
            await using var connection = new SqlConnection(ConnectionString());
            await connection.OpenAsync();
            await using var fallback = new SqlCommand(fallbackSql, connection);
            fallback.Parameters.Add("@prefix", System.Data.SqlDbType.NVarChar, 128).Value = prefix + "%";
            await using var reader = await fallback.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                var sheetName = reader.IsDBNull(0) ? "" : reader.GetString(0);
                var tableName = reader.IsDBNull(1) ? "" : reader.GetString(1);

                if (!string.IsNullOrWhiteSpace(sheetName) && !string.IsNullOrWhiteSpace(tableName))
                {
                    result.Add(new SheetOption
                    {
                        Name = sheetName.Trim(),
                        Key = tableName.Trim(),
                        RowCount = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                        ImportedAtUtc = reader.IsDBNull(3) ? DateTime.MinValue : reader.GetDateTime(3),
                        Imported = true
                    });
                }
            }
        }
        catch (SqlException)
        {
            // Nothing more to try - the controller reports the real error.
        }

        return result
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.ImportedAtUtc).ThenByDescending(x => x.RowCount).First())
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Loads every WorkbookSheetCatalog row for this workbook that still has
    /// a real backing table, keyed by sheet name (case-insensitive) so
    /// ListSheetsAsync can overlay accurate imported metadata onto whatever
    /// it reads directly from the Excel file.
    /// </summary>
    private async Task<Dictionary<string, SheetOption>> LoadCatalogEntriesAsync(string workbook)
    {
        var byName = new Dictionary<string, SheetOption>(StringComparer.OrdinalIgnoreCase);

        const string catalogSql = @"
SELECT c.SheetName, c.TableName, d.[RowCount], d.ImportedAtUtc
FROM [dbo].[WorkbookSheetCatalog] c
INNER JOIN [dbo].[DynamicTables] d ON LTRIM(RTRIM(d.TableName)) = LTRIM(RTRIM(c.TableName))
WHERE LTRIM(RTRIM(c.WorkbookName)) = LTRIM(RTRIM(@workbook))
ORDER BY c.SheetName;";

        try
        {
            await using var connection = new SqlConnection(ConnectionString());
            await connection.OpenAsync();
            await using var command = new SqlCommand(catalogSql, connection);
            command.Parameters.Add("@workbook", System.Data.SqlDbType.NVarChar, 260).Value = workbook;
            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                var sheetName = reader.IsDBNull(0) ? "" : reader.GetString(0);
                var tableName = reader.IsDBNull(1) ? "" : reader.GetString(1);

                if (!string.IsNullOrWhiteSpace(sheetName) && !string.IsNullOrWhiteSpace(tableName))
                {
                    byName[sheetName.Trim()] = new SheetOption
                    {
                        Name = sheetName.Trim(),
                        Key = tableName.Trim(),
                        RowCount = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                        ImportedAtUtc = reader.IsDBNull(3) ? DateTime.MinValue : reader.GetDateTime(3),
                        Imported = true
                    };
                }
            }
        }
        catch (SqlException)
        {
            // Treated the same as "nothing registered yet" by the caller.
        }

        return byName;
    }

    /// <summary>
    /// Reads every worksheet directly out of the physical Excel file for
    /// this workbook, using the exact table-key naming convention
    /// ExcelImportService/DynamicSheetImportService would use if the sheet
    /// were imported. Returns an empty list if the file cannot be found or
    /// opened, so callers can fall back to whatever the SQL catalog knows.
    /// </summary>
    private List<SheetOption> ReadSheetsFromFile(string workbook)
    {
        var result = new List<SheetOption>();

        var workbookPath = FindWorkbookFile(workbook);
        if (string.IsNullOrWhiteSpace(workbookPath) || !File.Exists(workbookPath))
            return result;

        try
        {
            using var excel = new XLWorkbook(workbookPath);
            var prefix = BuildWorkbookPrefix(workbook);

            foreach (var worksheet in excel.Worksheets)
            {
                var tableName = BuildStoredTableName(prefix, worksheet.Name);
                var usedRows = worksheet.RowsUsed().Count();
                var rowCount = worksheet.Name.Equals("00_README", StringComparison.OrdinalIgnoreCase)
                    ? usedRows
                    : Math.Max(0, usedRows - 1);

                result.Add(new SheetOption
                {
                    Name = worksheet.Name.Trim(),
                    Key = tableName,
                    RowCount = rowCount,
                    ImportedAtUtc = DateTime.MinValue,
                    Imported = false
                });
            }
        }
        catch
        {
            // Corrupt/locked file: behave as if it could not be found.
            result.Clear();
        }

        return result;
    }

    private static string BuildWorkbookPrefix(string workbookName)
    {
        var baseName = Path.GetFileNameWithoutExtension(workbookName);
        var cleanBaseName = Regex.Replace(baseName, "[^A-Za-z0-9_]", "_");
        cleanBaseName = cleanBaseName.Length > 45 ? cleanBaseName[..45] : cleanBaseName;
        return "Excel_MIS__" + cleanBaseName + "__";
    }

    /// <summary>
    /// Imports the single worksheet backing <paramref name="key"/> on demand,
    /// for the case where the Self-Service Designer listed a sheet straight
    /// from the Excel file (see ReadSheetsFromFile) that has never actually
    /// been imported into SQL yet. Takes the DynamicSheetImportService as a
    /// parameter rather than a constructor dependency to avoid a circular
    /// dependency (DynamicSheetImportService already depends on this class).
    /// Returns true if the sheet is now available in DynamicTables.
    /// </summary>
    public async Task<bool> TryImportSheetForKeyAsync(string key, DynamicSheetImportService dynamicImporter)
    {
        if (string.IsNullOrWhiteSpace(key) || !key.StartsWith("Excel_MIS__", StringComparison.OrdinalIgnoreCase))
            return false;

        await EnsureSchemaAsync();

        foreach (var name in await ListCandidateWorkbookNamesAsync())
        {
            var prefix = BuildWorkbookPrefix(name);
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var path = FindWorkbookFile(name);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                continue;

            try
            {
                using var excel = new XLWorkbook(path);

                foreach (var worksheet in excel.Worksheets)
                {
                    var candidateKey = BuildStoredTableName(prefix, worksheet.Name);
                    if (!string.Equals(candidateKey, key, StringComparison.OrdinalIgnoreCase))
                        continue;

                    await dynamicImporter.StoreAsync(worksheet, prefix);
                    await _db.SaveChangesAsync();
                    await RegisterAsync(name, worksheet.Name, candidateKey);
                    return true;
                }
            }
            catch
            {
                // Try the next candidate workbook.
            }
        }

        return false;
    }

    /// <summary>
    /// Every workbook name worth trying when reverse-matching a table key:
    /// everything already registered in the catalog, plus every .xlsx file
    /// sitting in the sample-data / configured storage folders (covers a
    /// workbook that was never formally imported yet).
    /// </summary>
    private async Task<List<string>> ListCandidateWorkbookNamesAsync()
    {
        var names = new List<string>();

        try
        {
            names.AddRange((await ListWorkbooksAsync()).Select(x => x.Name));
        }
        catch
        {
            // Continue with whatever files can be found on disk.
        }

        var directories = new List<string> { Path.Combine(AppContext.BaseDirectory, "SampleData") };

        var contentRoot = _configuration["ContentRootPath"];
        if (!string.IsNullOrWhiteSpace(contentRoot))
            directories.Add(Path.Combine(contentRoot, "SampleData"));

        var storage = _configuration["ImportFiles:StoragePath"];
        if (!string.IsNullOrWhiteSpace(storage))
            directories.Add(storage);

        foreach (var dir in directories.Distinct())
        {
            if (!Directory.Exists(dir))
                continue;

            names.AddRange(Directory.EnumerateFiles(dir, "*.xlsx").Select(Path.GetFileName)!);
        }

        return names
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList()!;
    }

    /// <summary>
    /// Explains WHY ListSheetsAsync came back empty for a workbook, instead
    /// of leaving the UI to show an unhelpful "No worksheets were found"
    /// with no way to tell which of several possible causes is at play:
    /// the workbook name itself doesn't match anything, the catalog rows
    /// exist but their tables are gone, or the tables exist under a
    /// differently-named workbook than the one that was selected.
    /// </summary>
    public async Task<string> DiagnoseEmptySheetsAsync(string workbookName)
    {
        var workbook = (workbookName ?? "").Trim();
        if (workbook.Length == 0)
            return "No workbook was selected.";

        await using var connection = new SqlConnection(ConnectionString());
        await connection.OpenAsync();

        async Task<int> CountAsync(string sql, string paramName, string value)
        {
            await using var command = new SqlCommand(sql, connection);
            command.Parameters.Add(paramName, System.Data.SqlDbType.NVarChar, 260).Value = value;
            var value2 = await command.ExecuteScalarAsync();
            return value2 is null or DBNull ? 0 : Convert.ToInt32(value2);
        }

        var catalogRows = await CountAsync(
            "SELECT COUNT(*) FROM [dbo].[WorkbookSheetCatalog] WHERE LTRIM(RTRIM(WorkbookName)) = LTRIM(RTRIM(@workbook));",
            "@workbook", workbook);

        var baseName = Path.GetFileNameWithoutExtension(workbook);
        var cleanBaseName = System.Text.RegularExpressions.Regex.Replace(baseName, "[^A-Za-z0-9_]", "_");
        cleanBaseName = cleanBaseName.Length > 45 ? cleanBaseName[..45] : cleanBaseName;
        var prefix = "Excel_MIS__" + cleanBaseName + "__";

        var dynamicRowsByPrefix = await CountAsync(
            "SELECT COUNT(*) FROM [dbo].[DynamicTables] WHERE TableName LIKE @prefix;",
            "@prefix", prefix + "%");

        var joinedRows = await CountAsync(
            @"SELECT COUNT(*)
FROM [dbo].[WorkbookSheetCatalog] c
INNER JOIN [dbo].[DynamicTables] d ON LTRIM(RTRIM(d.TableName)) = LTRIM(RTRIM(c.TableName))
WHERE LTRIM(RTRIM(c.WorkbookName)) = LTRIM(RTRIM(@workbook));",
            "@workbook", workbook);

        var totalCatalogWorkbooks = await CountAsync(
            "SELECT COUNT(DISTINCT WorkbookName) FROM [dbo].[WorkbookSheetCatalog];",
            "@workbook", workbook);

        if (catalogRows == 0 && dynamicRowsByPrefix == 0)
        {
            return $"No data was found anywhere for workbook name '{workbook}' " +
                   $"(expected table prefix '{prefix}'). The import for this exact " +
                   "filename may not have completed, or it was imported under a " +
                   $"different name. {totalCatalogWorkbooks} other workbook name(s) " +
                   "are currently registered.";
        }

        if (catalogRows == 0 && dynamicRowsByPrefix > 0)
        {
            return $"Found {dynamicRowsByPrefix} imported sheet table(s) matching this " +
                   "workbook's naming pattern, but none are registered in the workbook " +
                   "catalog under this exact name. Re-importing the file should repair " +
                   "this automatically.";
        }

        if (catalogRows > 0 && joinedRows == 0)
        {
            return $"Found {catalogRows} catalog entr{(catalogRows == 1 ? "y" : "ies")} " +
                   "for this workbook, but none of their backing tables currently exist " +
                   "in DynamicTables (they may have been dropped or cleared). " +
                   "Re-import the workbook to rebuild them.";
        }

        return $"Found {catalogRows} catalog entries and {joinedRows} joined sheet(s) " +
               "for this workbook, but the sheet list still came back empty. This may " +
               "indicate a data issue in the worksheet rows themselves.";
    }

    private string? FindWorkbookFile(string workbookName)
    {
        var candidates = new List<string>();

        var samplePath = Path.Combine(
            AppContext.BaseDirectory,
            "SampleData",
            Path.GetFileName(workbookName));
        candidates.Add(samplePath);

        var contentRoot = _configuration["ContentRootPath"];
        if (!string.IsNullOrWhiteSpace(contentRoot))
            candidates.Add(Path.Combine(contentRoot, "SampleData", Path.GetFileName(workbookName)));

        var storage = _configuration["ImportFiles:StoragePath"];
        if (!string.IsNullOrWhiteSpace(storage))
            candidates.Add(Path.Combine(storage, Path.GetFileName(workbookName)));

        var exact = candidates.FirstOrDefault(File.Exists);
        if (exact is not null)
            return exact;

        // Fuzzy fallback: the exact file name could not be found anywhere.
        // Scan the sample-data and configured storage folders for the
        // closest-named .xlsx file, ignoring letter case and a trailing
        // duplicate-download suffix like " (1)" or " - Copy". This keeps a
        // workbook resolvable even after it is re-uploaded/re-downloaded
        // under a slightly different file name than the one originally
        // registered in the catalog.
        var targetKey = NormalizeFileKey(workbookName);
        if (targetKey.Length == 0)
            return null;

        var searchDirs = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "SampleData")
        };

        if (!string.IsNullOrWhiteSpace(contentRoot))
            searchDirs.Add(Path.Combine(contentRoot, "SampleData"));

        if (!string.IsNullOrWhiteSpace(storage))
            searchDirs.Add(storage);

        foreach (var dir in searchDirs.Distinct())
        {
            if (!Directory.Exists(dir))
                continue;

            var match = Directory.EnumerateFiles(dir, "*.xlsx")
                .FirstOrDefault(x => NormalizeFileKey(Path.GetFileName(x)) == targetKey);

            if (!string.IsNullOrWhiteSpace(match))
                return match;
        }

        return null;
    }

    private static string BuildStoredTableName(string prefix, string sheetName)
    {
        var cleanSheet = System.Text.RegularExpressions.Regex.Replace(
            sheetName.Trim(), "[^A-Za-z0-9_]", "_");
        cleanSheet = string.IsNullOrWhiteSpace(cleanSheet) ? "Sheet" : cleanSheet;
        var maximumLength = Math.Max(1, 120 - prefix.Length);
        if (cleanSheet.Length > maximumLength)
            cleanSheet = cleanSheet[..maximumLength];
        return prefix + cleanSheet;
    }

    /// <summary>
    /// Removes a single sheet's registration. Must be called whenever the
    /// backing table is dropped (see DynamicSheetImportService.DeleteAsync),
    /// otherwise the sheet keeps showing up in the Self-Service Designer as
    /// a phantom "0 rows" dataset that fails to load.
    /// </summary>
    public async Task RemoveAsync(string tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            return;

        try
        {
            await EnsureSchemaAsync();
            await using var connection = new SqlConnection(ConnectionString());
            await connection.OpenAsync();
            const string sql = "DELETE FROM [dbo].[WorkbookSheetCatalog] WHERE TableName = @table;";
            await using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@table", tableName.Trim());
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException)
        {
            // Nothing to clean up if the catalog table doesn't exist yet.
        }
    }

    /// <summary>
    /// Removes every sheet registration for the given table names in one
    /// pass. Used by DynamicSheetImportService.DeleteAllAsync so a
    /// "Clear data" no longer leaves orphaned entries behind.
    /// </summary>
    public async Task RemoveAllAsync(IEnumerable<string> tableNames)
    {
        var names = (tableNames ?? Enumerable.Empty<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (names.Count == 0)
            return;

        try
        {
            await EnsureSchemaAsync();
            await using var connection = new SqlConnection(ConnectionString());
            await connection.OpenAsync();

            foreach (var name in names)
            {
                const string sql = "DELETE FROM [dbo].[WorkbookSheetCatalog] WHERE TableName = @table;";
                await using var command = new SqlCommand(sql, connection);
                command.Parameters.AddWithValue("@table", name.Trim());
                await command.ExecuteNonQueryAsync();
            }
        }
        catch (SqlException)
        {
            // Nothing to clean up if the catalog table doesn't exist yet.
        }
    }

    public async Task<(string? Workbook, string? Sheet)> FindByTableAsync(string tableName)
    {
        await EnsureSchemaAsync();
        await using var connection = new SqlConnection(ConnectionString());
        await connection.OpenAsync();
        const string sql = @"
SELECT TOP 1 WorkbookName, SheetName
FROM [dbo].[WorkbookSheetCatalog]
WHERE TableName = @table;";
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@table", tableName ?? "");
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return (null, null);
        return (reader.GetString(0), reader.GetString(1));
    }

    private string ConnectionString() =>
        _configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("DefaultConnection is not configured.");
}

public sealed class WorkbookOption
{
    public string Name { get; set; } = "";
    public int SheetCount { get; set; }
}

public sealed class SheetOption
{
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
    public int RowCount { get; set; }
    public DateTime ImportedAtUtc { get; set; }

    /// <summary>
    /// True when this sheet already has a backing SQL table. False means it
    /// was discovered by reading the Excel file directly and will be
    /// imported automatically the first time its data is requested.
    /// </summary>
    public bool Imported { get; set; }
}
