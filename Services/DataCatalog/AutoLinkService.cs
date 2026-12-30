using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Data;
using MIS.KPI.Models.Relations;

namespace MIS.KPI.Services.DataCatalog;

/// <summary>What the automatic linking step did after an import.</summary>
public sealed record AutoLinkResult(int Created, int Refreshed, List<string> Notes);

/// <summary>
/// Runs after every SharePoint sync so freshly imported sheets are connected to the
/// data that is already in the system, using the existing Global Relations feature:
///  1) relations that use a re-imported table are refreshed (their joined table is rebuilt), and
///  2) each newly imported table is compared with the tables already stored; when they
///     share an ID-like column whose values really match, a relation is created for them.
/// Linking is deliberately conservative - a wrong link is worse than a missing one.
/// </summary>
public sealed class AutoLinkService
{
    private const int MaxRowsPerTable = 20000;   // relations are built in memory
    private const int MaxNewRelationsPerRun = 10;
    private const string GlobalPrefix = "GlobalRel_";

    // Column names that look like a real key (order_id, TicketNo, project_code ...).
    private static readonly Regex SnakeKey = new(@"(^|_)(id|code|key|no|num|number|ref)$", RegexOptions.IgnoreCase);
    private static readonly Regex CamelKey = new(@"[a-z](Id|Code|Key|No|Number|Ref)$");
    // Bare row-number style columns are never used - every table has them.
    private static readonly HashSet<string> NeverKeys = new(StringComparer.OrdinalIgnoreCase)
        { "id", "no", "nr", "sn", "num", "number", "index", "row", "rowid", "rownumber", "fy", "month", "year", "period" };
    private static readonly Regex SafeName = new(@"^[A-Za-z0-9_]+$");

    private readonly AppDbContext _db;
    private readonly GlobalRelationService _relations;
    private readonly IConfiguration _configuration;
    private readonly LogService _logs;

    public AutoLinkService(AppDbContext db, GlobalRelationService relations, IConfiguration configuration, LogService logs)
    {
        _db = db;
        _relations = relations;
        _configuration = configuration;
        _logs = logs;
    }

    public async Task<AutoLinkResult> RunAsync(DateTime importedSinceUtc, string username, CancellationToken ct = default)
    {
        var notes = new List<string>();
        var created = 0;
        var refreshed = 0;

        var all = await _db.DynamicTables.AsNoTracking()
            .Where(x => !x.TableName.StartsWith(GlobalPrefix))
            .ToListAsync(ct);

        var changed = all.Where(x => x.ImportedAtUtc >= importedSinceUtc).ToList();
        if (changed.Count == 0)
            return new AutoLinkResult(0, 0, notes);

        var changedNames = new HashSet<string>(changed.Select(x => x.TableName), StringComparer.OrdinalIgnoreCase);

        // ---- 1) refresh relations that already use a re-imported table ---------
        var existing = await _db.GlobalRelations.AsNoTracking()
            .Include(x => x.Endpoints)
            .ToListAsync(ct);

        foreach (var relation in existing.Where(r => r.Endpoints.Any(e => changedNames.Contains(e.TableName))))
        {
            try
            {
                await _relations.RefreshRelationAsync(relation.Id);
                refreshed++;
            }
            catch (Exception ex)
            {
                notes.Add($"could not refresh '{relation.Name}': {ex.Message}");
            }
        }

        // ---- 2) link new tables with tables that are already in the system ------
        var linkedPairs = existing
            .Select(r => r.Endpoints.Select(e => e.TableName).ToHashSet(StringComparer.OrdinalIgnoreCase))
            .ToList();

        // Two workbooks can hold sheets with the same names.
        var usedNames = existing.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        int? localConnectionId = null;

        foreach (var fresh in changed)
        {
            foreach (var other in all)
            {
                ct.ThrowIfCancellationRequested();

                if (created >= MaxNewRelationsPerRun) break;
                if (string.Equals(fresh.TableName, other.TableName, StringComparison.OrdinalIgnoreCase)) continue;

                // when both tables are new, only look at each pair once
                if (changedNames.Contains(other.TableName) &&
                    string.CompareOrdinal(fresh.TableName, other.TableName) > 0) continue;

                // The same sheet from another workbook is a second copy, not a related table.
                if (string.Equals(fresh.SheetName, other.SheetName, StringComparison.OrdinalIgnoreCase)) continue;

                if (fresh.RowCount == 0 || other.RowCount == 0) continue;
                if (fresh.RowCount > MaxRowsPerTable || other.RowCount > MaxRowsPerTable) continue;

                if (linkedPairs.Any(p => p.Contains(fresh.TableName) && p.Contains(other.TableName))) continue;

                try
                {
                    var key = await FindSharedKeyAsync(fresh, other, ct);
                    if (key is null) continue;

                    localConnectionId ??= await _relations.EnsureLocalConnectionAsync();

                    var aliasA = MakeAlias(fresh.SheetName, "A");
                    var aliasB = MakeAlias(other.SheetName, "B");
                    if (string.Equals(aliasA, aliasB, StringComparison.OrdinalIgnoreCase)) aliasB += "_2";

                    var baseName = Truncate($"Auto {fresh.SheetName} - {other.SheetName} ({key})", 100);
                    var name = baseName;
                    for (var copy = 2; !usedNames.Add(name); copy++)
                        name = $"{baseName} {copy}";

                    await _relations.CreateRelationAsync(new RelationCreateViewModel
                    {
                        Name = name,
                        Endpoints =
                        {
                            new RelationEndpointInputModel
                            {
                                DatabaseConnectionId = localConnectionId.Value, Alias = aliasA,
                                SchemaName = "dbo", TableName = fresh.TableName, KeyColumn = key
                            },
                            new RelationEndpointInputModel
                            {
                                DatabaseConnectionId = localConnectionId.Value, Alias = aliasB,
                                SchemaName = "dbo", TableName = other.TableName, KeyColumn = key
                            }
                        }
                    }, username);

                    linkedPairs.Add(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fresh.TableName, other.TableName });
                    created++;
                }
                catch (Exception ex)
                {
                    notes.Add($"could not link '{fresh.SheetName}' with '{other.SheetName}': {ex.Message}");
                }
            }
        }

        if (created > 0 || refreshed > 0)
            _logs.Add(username, "AutoLink", $"Auto-link: {created} new relation(s), {refreshed} refreshed.");

        return new AutoLinkResult(created, refreshed, notes);
    }

    /// <summary>
    /// Returns a column name both tables have that behaves like a key: it looks like an ID,
    /// is (almost) unique in at least one table, and its values really overlap.
    /// </summary>
    private async Task<string?> FindSharedKeyAsync(DynamicTableCatalogEntity a, DynamicTableCatalogEntity b, CancellationToken ct)
    {
        var colsA = Split(a.ColumnsCsv);
        var colsB = Split(b.ColumnsCsv).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidates = colsA
            .Where(c => colsB.Contains(c) && SafeName.IsMatch(c) && !NeverKeys.Contains(c) &&
                        (SnakeKey.IsMatch(c) || CamelKey.IsMatch(c)))
            .ToList();
        if (candidates.Count == 0) return null;

        await using var connection = new SqlConnection(
            _configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("DefaultConnection is not configured."));
        await connection.OpenAsync(ct);

        foreach (var column in candidates)
        {
            var (filledA, distinctA) = await CountAsync(connection, a.TableName, column, ct);
            var (filledB, distinctB) = await CountAsync(connection, b.TableName, column, ct);
            if (filledA == 0 || filledB == 0) continue;

            var uniqueA = (double)distinctA / filledA;
            var uniqueB = (double)distinctB / filledB;
            if (uniqueA < 0.95 && uniqueB < 0.95) continue;   // not key-like in either table

            var overlap = await OverlapAsync(connection, a.TableName, b.TableName, column, ct);
            if (overlap >= 1 && overlap >= 0.5 * Math.Min(distinctA, distinctB))
                return column;
        }

        return null;
    }

    private static async Task<(int Filled, int Distinct)> CountAsync(
        SqlConnection connection, string table, string column, CancellationToken ct)
    {
        var value = $"NULLIF(LTRIM(RTRIM(CAST({Q(column)} AS NVARCHAR(450)))), '')";
        var sql = $"SELECT COUNT({value}), COUNT(DISTINCT {value}) FROM {Q(table)}";
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    private static async Task<int> OverlapAsync(
        SqlConnection connection, string tableA, string tableB, string column, CancellationToken ct)
    {
        var value = $"NULLIF(LTRIM(RTRIM(CAST({Q(column)} AS NVARCHAR(450)))), '')";
        var sql = $@"
SELECT COUNT(*) FROM
 (SELECT DISTINCT {value} AS v FROM {Q(tableA)}) x
 JOIN (SELECT DISTINCT {value} AS v FROM {Q(tableB)}) y ON x.v = y.v
WHERE x.v IS NOT NULL;";
        await using var command = new SqlCommand(sql, connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct));
    }

    private static List<string> Split(string csv) =>
        csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string MakeAlias(string sheetName, string fallback)
    {
        var clean = Regex.Replace(sheetName.Trim(), "[^A-Za-z0-9_]", "_");
        clean = string.IsNullOrWhiteSpace(clean) ? fallback : clean;
        return clean.Length > 40 ? clean[..40] : clean;
    }

    private static string Truncate(string value, int max) => value.Length > max ? value[..max] : value;

    private static string Q(string identifier) => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";
}
