using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace MIS.KPI.Services.Import;

/// <summary>
/// Remembers which typed rows (MisProjects, MisKaizens, ...) came from which
/// imported sheet. Importing the same sheet again can then replace its rows
/// instead of adding edited rows beside the old ones, and deleting a dataset
/// removes its figures from the dashboards as well.
/// </summary>
public sealed class ImportedRowTracker
{
    private const int InsertBatch = 500;
    private readonly IConfiguration _configuration;

    public ImportedRowTracker(IConfiguration configuration) => _configuration = configuration;

    public async Task EnsureSchemaAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = new SqlCommand(@"
IF OBJECT_ID(N'[dbo].[ImportedRowSources]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ImportedRowSources]
    (
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [SheetKey] NVARCHAR(128) NOT NULL,
        [EntityTable] NVARCHAR(128) NOT NULL,
        [RowId] INT NOT NULL
    );
END", connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Row ids previously imported from this sheet, by typed table.</summary>
    public async Task<List<(string Table, int RowId)>> GetAsync(string sheetKey)
    {
        var rows = new List<(string, int)>();
        await using var connection = await OpenAsync();
        await using var command = new SqlCommand(
            "SELECT [EntityTable], [RowId] FROM [dbo].[ImportedRowSources] WHERE [SheetKey] = @sheet", connection);
        command.Parameters.AddWithValue("@sheet", sheetKey);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add((reader.GetString(0), reader.GetInt32(1)));
        return rows;
    }

    /// <summary>Replaces what is remembered for this sheet.</summary>
    public async Task ReplaceAsync(string sheetKey, IEnumerable<(string Table, int RowId)> rows)
    {
        await using var connection = await OpenAsync();
        await ForgetAsync(connection, sheetKey);

        foreach (var table in rows.GroupBy(x => x.Table))
        {
            foreach (var batch in table.Select(x => x.RowId).Chunk(InsertBatch))
            {
                var values = string.Join(", ", batch.Select(id => $"(@sheet, @table, {id})"));
                await using var insert = new SqlCommand(
                    $"INSERT INTO [dbo].[ImportedRowSources] ([SheetKey], [EntityTable], [RowId]) VALUES {values}",
                    connection);
                insert.Parameters.AddWithValue("@sheet", sheetKey);
                insert.Parameters.AddWithValue("@table", table.Key);
                await insert.ExecuteNonQueryAsync();
            }
        }
    }

    /// <summary>Deletes the typed rows this sheet produced.</summary>
    public async Task DeleteRowsAsync(string sheetKey)
    {
        var tables = (await GetAsync(sheetKey)).Select(x => x.Table).Distinct().ToList();
        await using var connection = await OpenAsync();

        foreach (var table in tables.Where(x => Regex.IsMatch(x, "^[A-Za-z]+$")))
        {
            await using var delete = new SqlCommand(
                $"DELETE FROM [dbo].[{table}] WHERE [Id] IN (SELECT [RowId] FROM [dbo].[ImportedRowSources] " +
                "WHERE [SheetKey] = @sheet AND [EntityTable] = @table)", connection);
            delete.Parameters.AddWithValue("@sheet", sheetKey);
            delete.Parameters.AddWithValue("@table", table);
            await delete.ExecuteNonQueryAsync();
        }

        await ForgetAsync(connection, sheetKey);
    }

    public async Task ClearAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = new SqlCommand("DELETE FROM [dbo].[ImportedRowSources]", connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ForgetAsync(SqlConnection connection, string sheetKey)
    {
        await using var command = new SqlCommand(
            "DELETE FROM [dbo].[ImportedRowSources] WHERE [SheetKey] = @sheet", connection);
        command.Parameters.AddWithValue("@sheet", sheetKey);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<SqlConnection> OpenAsync()
    {
        var connection = new SqlConnection(
            _configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("DefaultConnection is not configured."));
        await connection.OpenAsync();
        return connection;
    }
}
