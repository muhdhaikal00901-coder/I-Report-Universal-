using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Dashboard;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Services.DataCatalog;

public sealed class DataCatalogService
{
    private readonly AppDbContext _db;
    private readonly DynamicSheetImportService _dynamic;
    private readonly WorkbookCatalogService _workbooks;
    private readonly CalculatedFieldService _formulas;

    public DataCatalogService(
        AppDbContext db,
        DynamicSheetImportService dynamic,
        WorkbookCatalogService workbooks,
        CalculatedFieldService formulas)
    {
        _db = db;
        _dynamic = dynamic;
        _workbooks = workbooks;
        _formulas = formulas;
    }

    public async Task<List<DatasetInfo>> ListAsync()
    {
        var result = new List<DatasetInfo>();

        AddKnown(result, "MisMonthly", "MIS Monthly", await _db.MisMonthly.CountAsync());
        AddKnown(result, "MisCMonthly", "MIS CMonthly", await _db.MisCMonthly.CountAsync());
        AddKnown(result, "MisProjects", "MIS Projects", await _db.MisProjects.CountAsync());
        AddKnown(result, "MisHighlights", "MIS Highlights", await _db.MisHighlights.CountAsync());
        AddKnown(result, "MisKaizens", "MIS Kaizen", await _db.MisKaizens.CountAsync());
        AddKnown(result, "MisTargets", "MIS Targets", await _db.MisTargets.CountAsync());
        AddKnown(result, "MisScoreCards", "MIS Scorecard", await _db.MisScoreCards.CountAsync());
        AddKnown(result, "MisSecurities", "MIS Security", await _db.MisSecurities.CountAsync());
        AddKnown(result, "MisSecurityThreats", "MIS Security Threats", await _db.MisSecurityThreats.CountAsync());
        AddKnown(result, "MisSumKaizens", "MIS Sum Kaizen", await _db.MisSumKaizens.CountAsync());
        AddKnown(result, "MisGovernance", "Governance", await _db.MisGovernance.CountAsync());
        AddKnown(result, "MisSafety", "Safety", await _db.MisSafety.CountAsync());
        AddKnown(result, "MisDigitalAdoption", "Digital Adoption", await _db.MisDigitalAdoption.CountAsync());
        AddKnown(result, "MisOpex", "MIS OPEX", await _db.MisOpex.CountAsync());
        AddKnown(result, "MisKpiWeights", "KPI Weights", await _db.MisKpiWeights.CountAsync());
        AddKnown(result, "MisStageGates", "Stage Gates", await _db.MisStageGates.CountAsync());

        // main workbook sheets that were previously missing from
        // Data Explorer / Chart Builder even though the importer stored them.
        AddKnown(result, "KpiMaster", "KPI Master", await _db.KpiMaster.CountAsync());
        AddKnown(result, "KpiScoreSnapshots", "KPI Score Snapshot", await _db.KpiScoreSnapshots.CountAsync());
        AddKnown(result, "HelpdeskTickets", "Helpdesk Tickets", await _db.HelpdeskTickets.CountAsync());

        var custom = await _dynamic.ListAsync();
        var globalRelationTables = new HashSet<string>(
            await _db.GlobalRelations
                .Select(x => x.GlobalTableName)
                .ToListAsync(),
            StringComparer.OrdinalIgnoreCase);

        // Template sheets (fact_* / dim_*) that have no typed SQL table of their own
        // (e.g. fact_incident_log, fact_asset_inventory) are still real imported
        // tables. List them together with the other MIS database tables so all
        // 30 template datasets can be chosen under "Database tables".
        // custom is newest-first, so GroupBy + First keeps the latest import of a sheet.
        var promoted = custom
            .Where(IsTemplateDatabaseSheet)
            .GroupBy(x => x.SheetName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        var promotedKeys = new HashSet<string>(
            promoted.Select(x => x.TableName),
            StringComparer.OrdinalIgnoreCase);

        result.AddRange(promoted.Select(x => new DatasetInfo
        {
            Key = x.TableName,
            Label = FriendlySheetLabel(x.SheetName),
            SheetName = x.SheetName,
            ImportedAtUtc = x.ImportedAtUtc,
            Source = "Imported Excel",
            RowCount = x.RowCount
        }));

        result.AddRange(custom.Where(x => !promotedKeys.Contains(x.TableName)).Select(x => new DatasetInfo
        {
            Key = x.TableName,
            Label = x.TableName.StartsWith("Excel_", StringComparison.OrdinalIgnoreCase)
                ? $"Excel: {x.SheetName}"
                : x.SheetName,
            SheetName = x.SheetName,
            ImportedAtUtc = x.ImportedAtUtc,
            Source = globalRelationTables.Contains(x.TableName)
                ? "Global Relation"
                : x.TableName.StartsWith("Excel_", StringComparison.OrdinalIgnoreCase)
                    ? "Excel / Complete Raw Sheet"
                    : "Excel / Dynamic",
            RowCount = x.RowCount
        }));

        return result
            .OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Reads a dataset and adds its calculated columns.
    ///
    /// Everything that draws data goes through here - Data Explorer, the
    /// visual builder's field pickers and preview, DashboardWidgetService
    /// (cards, tables, charts), ChartDataController, DataFlow, the workbook
    /// pages and the live KPI scorer. Applying formulas at this one point is
    /// what makes a formula appear everywhere at once; teaching each surface
    /// to evaluate them separately is how the card and the chart beside it
    /// start disagreeing.
    /// </summary>
    public async Task<DatasetData?> ReadAsync(string key)
    {
        var data = await ReadRawAsync(key);
        await _formulas.ApplyAsync(key, data);
        return data;
    }

    /// <summary>
    /// Reads SEVERAL datasets and stacks them into one.
    ///
    /// A visual can be pointed at more than one sheet - "Annual Budget FY2627"
    /// beside "Annual Budget FY2526", or the same monthly sheet from three
    /// files. There is no key to join those on, so the only honest
    /// combination is a UNION: rows appended in the order the datasets were
    /// chosen, columns the union of their headers, and a cell a dataset does
    /// not have left blank rather than missing.
    ///
    /// A synthetic "Dataset" column is added naming the source of each row,
    /// which is what makes the union useful rather than merely bigger - put
    /// it on the X axis or in the legend and the visual compares the sources
    /// against each other.
    ///
    /// ONE key behaves exactly like ReadAsync, down to not adding that
    /// column, so nothing saved before multi-dataset visuals existed changes.
    /// </summary>
    public async Task<DatasetData?> ReadManyAsync(IEnumerable<string>? keys)
    {
        var wanted = (keys ?? [])
            .Select(x => (x ?? "").Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (wanted.Count == 0) return null;
        if (wanted.Count == 1) return await ReadAsync(wanted[0]);

        var parts = new List<(string Key, DatasetData Data)>();

        foreach (var key in wanted)
        {
            // One unreadable key must not take the whole visual down with it -
            // a sheet can be deleted or re-imported under another name long
            // after the visual that reads it was saved.
            var part = await ReadAsync(key);
            if (part is not null) parts.Add((key, part));
        }

        if (parts.Count == 0) return null;
        if (parts.Count == 1) return parts[0].Data;

        var headers = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (_, data) in parts)
            foreach (var header in data.Headers)
                if (seen.Add(header)) headers.Add(header);

        var sourceColumn = UniqueColumnName(MergedSourceColumn, seen);
        headers.Insert(0, sourceColumn);

        var merged = new DatasetData { Headers = headers };

        foreach (var (key, data) in parts)
        {
            foreach (var row in data.Rows)
            {
                // A guard, not a feature: three large sheets stacked together
                // would otherwise be held in memory in full for one chart.
                if (merged.Rows.Count >= MergedRowLimit) return merged;

                var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [sourceColumn] = key
                };

                foreach (var header in headers)
                {
                    if (header.Equals(sourceColumn, StringComparison.OrdinalIgnoreCase)) continue;
                    copy[header] = Cell(row, header);
                }

                merged.Rows.Add(copy);
            }
        }

        return merged;
    }

    /// <summary>Name of the column naming each row's source dataset.</summary>
    public const string MergedSourceColumn = "Dataset";

    /// <summary>Ceiling on a stacked read. See the note in ReadManyAsync.</summary>
    private const int MergedRowLimit = 250_000;

    // The row dictionaries come from several readers and are not all built
    // with the same comparer, so "Budget" and "budget" from two sheets have
    // to be resolved by hand rather than by TryGetValue alone.
    private static string Cell(Dictionary<string, string> row, string field)
    {
        if (row.TryGetValue(field, out var exact)) return exact ?? "";

        foreach (var pair in row)
            if (string.Equals(pair.Key, field, StringComparison.OrdinalIgnoreCase))
                return pair.Value ?? "";

        return "";
    }

    // A sheet of its own may already have a column called "Dataset". Taking
    // the name anyway would overwrite real data with the source label.
    private static string UniqueColumnName(string wanted, HashSet<string> taken)
    {
        if (taken.Add(wanted)) return wanted;

        for (var i = 2; i < 100; i++)
        {
            var candidate = wanted + " " + i;
            if (taken.Add(candidate)) return candidate;
        }

        return wanted + " " + Guid.NewGuid().ToString("N")[..6];
    }

    private async Task<DatasetData?> ReadRawAsync(string key)
    {
        var custom = await _db.DynamicTables
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.TableName == key);

        if (custom is not null)
            return await _dynamic.ReadAsync(key);

        var known = await ReadKnownAsync(key);
        if (known is not null)
            return known;

        // The key may refer to a worksheet the Self-Service Designer listed
        // straight from an Excel file (see WorkbookCatalogService.
        // ReadSheetsFromFile) that has never been imported into SQL yet.
        // Import it now, on demand, so a sheet that only just appeared in
        // the Dataset dropdown can actually be used right away.
        if (await _workbooks.TryImportSheetForKeyAsync(key, _dynamic))
            return await _dynamic.ReadAsync(key);

        return null;
    }

    private async Task<DatasetData?> ReadKnownAsync(string key)
    {
        return key switch
        {
            "MisMonthly" => await ConvertAsync(await _db.MisMonthly.AsNoTracking().ToListAsync()),
            "MisCMonthly" => await ConvertAsync(await _db.MisCMonthly.AsNoTracking().ToListAsync()),
            "MisProjects" => await ConvertAsync(await _db.MisProjects.AsNoTracking().ToListAsync()),
            "MisHighlights" => await ConvertAsync(await _db.MisHighlights.AsNoTracking().ToListAsync()),
            "MisKaizens" => await ConvertAsync(await _db.MisKaizens.AsNoTracking().ToListAsync()),
            "MisTargets" => await ConvertAsync(await _db.MisTargets.AsNoTracking().ToListAsync()),
            "MisScoreCards" => await ConvertAsync(await _db.MisScoreCards.AsNoTracking().ToListAsync()),
            "MisSecurities" => await ConvertAsync(await _db.MisSecurities.AsNoTracking().ToListAsync()),
            "MisSecurityThreats" => await ConvertAsync(await _db.MisSecurityThreats.AsNoTracking().ToListAsync()),
            "MisSumKaizens" => await ConvertAsync(await _db.MisSumKaizens.AsNoTracking().ToListAsync()),
            "MisGovernance" => await ConvertAsync(await _db.MisGovernance.AsNoTracking().ToListAsync()),
            "MisSafety" => await ConvertAsync(await _db.MisSafety.AsNoTracking().ToListAsync()),
            "MisDigitalAdoption" => await ConvertAsync(await _db.MisDigitalAdoption.AsNoTracking().ToListAsync()),
            "MisOpex" => await ConvertAsync(await _db.MisOpex.AsNoTracking().ToListAsync()),
            "MisKpiWeights" => await ConvertAsync(await _db.MisKpiWeights.AsNoTracking().ToListAsync()),
            "MisStageGates" => await ConvertAsync(await _db.MisStageGates.AsNoTracking().ToListAsync()),
            "KpiMaster" => await ConvertAsync(await _db.KpiMaster.AsNoTracking().ToListAsync()),
            "KpiScoreSnapshots" => await ConvertAsync(await _db.KpiScoreSnapshots.AsNoTracking().ToListAsync()),
            "HelpdeskTickets" => await ConvertAsync(await _db.HelpdeskTickets.AsNoTracking().ToListAsync()),
            _ => null
        };
    }

    private static bool IsTemplateDatabaseSheet(DynamicTableCatalogEntity x) =>
        x.RowCount > 0
        && x.TableName.StartsWith("Excel_", StringComparison.OrdinalIgnoreCase)
        && (x.SheetName.StartsWith("fact_", StringComparison.OrdinalIgnoreCase)
            || x.SheetName.StartsWith("dim_", StringComparison.OrdinalIgnoreCase))
        && !ExcelImportService.KnownSheetNames.Contains(x.SheetName);

    // "fact_incident_log" -> "Incident Log"
    private static string FriendlySheetLabel(string sheetName)
    {
        var name = sheetName;
        foreach (var prefix in new[] { "fact_", "dim_" })
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                name = name[prefix.Length..];

        var words = name.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]);
        return string.Join(' ', words);
    }

    private static void AddKnown(
        ICollection<DatasetInfo> target,
        string key,
        string label,
        int rowCount)
    {
        if (rowCount > 0)
        {
            target.Add(new DatasetInfo
            {
                Key = key,
                Label = label,
                Source = "Imported Excel",
                RowCount = rowCount
            });
        }
    }

    private static Task<DatasetData> ConvertAsync<T>(IReadOnlyList<T> rows)
    {
        var properties = typeof(T)
            .GetProperties()
            .Where(x => x.CanRead)
            .ToArray();

        var result = new DatasetData
        {
            Headers = properties.Select(x => x.Name).ToList(),
            Rows = rows.Select(row => properties.ToDictionary(
                property => property.Name,
                property => Convert.ToString(property.GetValue(row)) ?? ""))
                .ToList()
        };

        return Task.FromResult(result);
    }
}

// ======================================================================
// Calculated fields: stored formulas, applied by ReadAsync above.
// ======================================================================

/// <summary>
/// Stores the formulas built in Data Explorer and applies them to a dataset
/// as it is read.
///
/// The whole design rests on one fact: every chart, table, card, filter and
/// field picker in this application gets its data from
/// DataCatalogService.ReadAsync. Adding the calculated columns there means
/// none of those screens need to be taught about formulas - a formula just
/// shows up as another column in the list they already render. The
/// alternative, teaching each surface to evaluate formulas itself, is where
/// the card and the chart beside it start disagreeing.
/// </summary>
public sealed class CalculatedFieldService
{
    private readonly AppDbContext _db;

    // Scoped service, so this caches for one request only. A dashboard that
    // renders twelve widgets reads twelve datasets; without this that is
    // twelve identical SELECTs for the same handful of definitions.
    private List<CalculatedFieldEntity>? _cache;

    public CalculatedFieldService(AppDbContext db)
    {
        _db = db;
    }

    // ------------------------------------------------------------------
    // Reading
    // ------------------------------------------------------------------

    public async Task<List<CalculatedFieldEntity>> AllAsync()
    {
        return _cache ??= await _db.CalculatedFields
            .AsNoTracking()
            .OrderBy(x => x.DatasetKey)
            .ThenBy(x => x.Id)
            .ToListAsync();
    }

    public async Task<List<CalculatedFieldEntity>> ForDatasetAsync(string datasetKey)
    {
        if (string.IsNullOrWhiteSpace(datasetKey)) return [];

        return [.. (await AllAsync())
            .Where(x => x.DatasetKey.Equals(datasetKey, StringComparison.OrdinalIgnoreCase))];
    }

    public async Task<CalculatedFieldEntity?> GetAsync(int id) =>
        (await AllAsync()).FirstOrDefault(x => x.Id == id);

    /// <summary>Dataset keys that have at least one formula, for the tab's badge.</summary>
    public async Task<Dictionary<string, int>> CountsByDatasetAsync()
    {
        return (await AllAsync())
            .GroupBy(x => x.DatasetKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------
    // Applying
    // ------------------------------------------------------------------

    /// <summary>
    /// Appends every active formula for this dataset as an extra column.
    ///
    /// Formulas run in the order they were created, and each one can read the
    /// columns the earlier ones produced - so "Net" can be built, then
    /// "Net margin %" built on top of it. Ordering by Id makes a cycle
    /// impossible without any cycle detection: a formula can only ever see
    /// columns that already exist by the time it runs.
    /// </summary>
    public async Task ApplyAsync(string datasetKey, DatasetData? data)
    {
        if (data is null || string.IsNullOrWhiteSpace(datasetKey)) return;

        var fields = (await ForDatasetAsync(datasetKey))
            .Where(x => x.IsActive)
            .ToList();

        if (fields.Count == 0) return;

        foreach (var field in fields)
        {
            // Never shadow a real imported column. If the sheet gains a column
            // with the same name on a later import, the imported data wins and
            // the formula stands aside - silently rewriting a column the
            // department actually sent would be the worse failure.
            if (data.Headers.Any(h => h.Equals(field.Name, StringComparison.OrdinalIgnoreCase)))
                continue;

            var expression = CalculatedFieldExpression.FromJson(field.ExpressionJson);
            if (expression is null) continue;

            var decimals = Math.Clamp(field.Decimals, 0, 6);

            data.Headers.Add(field.Name);

            foreach (var row in data.Rows)
            {
                var value = expression.Evaluate(row, field.BlankAsZero);

                // Plain invariant number, no unit and no thousands separator.
                // Everything downstream re-parses this cell to aggregate it,
                // and a "92.4%" or "1,204 days" here would turn a SUM into a
                // zero further along.
                row[field.Name] = value is null
                    ? ""
                    : Math.Round(value.Value, decimals)
                        .ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    // ------------------------------------------------------------------
    // Writing
    // ------------------------------------------------------------------

    public async Task<(bool Ok, string Message)> SaveAsync(
        int? id,
        string datasetKey,
        string name,
        string description,
        CalculatedFieldExpression expression,
        string unit,
        int decimals,
        bool blankAsZero,
        bool isActive,
        IReadOnlyCollection<string> datasetHeaders,
        string user)
    {
        datasetKey = (datasetKey ?? "").Trim();
        name = (name ?? "").Trim();

        if (string.IsNullOrWhiteSpace(datasetKey))
            return (false, "Choose a dataset for this formula.");

        if (string.IsNullOrWhiteSpace(name))
            return (false, "Give the formula a column name.");

        if (name.Contains(','))
            return (false, "Column names cannot contain a comma - visuals store their selected fields as a comma-separated list.");

        if (name.Length > 150)
            return (false, "Keep the column name under 150 characters.");

        if (expression.First is null)
            return (false, "Pick a starting column or number.");

        var invalidOperator = expression.Steps
            .FirstOrDefault(x => !CalculatedFieldExpression.IsKnownOperator(x.Operator));

        if (invalidOperator is not null)
            return (false, $"'{invalidOperator.Operator}' is not an operation this builder knows.");

        // The column this formula is replacing, if any - so renaming is allowed
        // but colliding with a different definition is not.
        var existing = id.HasValue
            ? await _db.CalculatedFields.FirstOrDefaultAsync(x => x.Id == id.Value)
            : null;

        if (id.HasValue && existing is null)
            return (false, "That formula no longer exists.");

        var clashesWithImportedColumn = datasetHeaders
            .Any(h => h.Equals(name, StringComparison.OrdinalIgnoreCase))
            && !(existing is not null && existing.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (clashesWithImportedColumn)
            return (false, $"'{name}' is already a column in this dataset. Pick a different name.");

        var duplicate = await _db.CalculatedFields.AnyAsync(x =>
            x.DatasetKey == datasetKey &&
            x.Name == name &&
            (!id.HasValue || x.Id != id.Value));

        if (duplicate)
            return (false, $"A formula called '{name}' already exists on this dataset.");

        // A formula that reads itself can never produce a value - it runs
        // before its own column exists - so catch it here rather than letting
        // it save and quietly return blanks.
        if (expression.ReferencedFields()
            .Any(f => f.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return (false, "A formula cannot use its own column as an input.");
        }

        var json = expression.ToJson();

        if (json.Length > 4000)
            return (false, "That formula is too long. Break it into two formulas and build the second on the first.");

        var now = DateTime.UtcNow;

        if (existing is null)
        {
            _db.CalculatedFields.Add(new CalculatedFieldEntity
            {
                DatasetKey = datasetKey,
                Name = name,
                Description = (description ?? "").Trim(),
                ExpressionJson = json,
                Unit = (unit ?? "").Trim(),
                Decimals = Math.Clamp(decimals, 0, 6),
                BlankAsZero = blankAsZero,
                IsActive = isActive,
                CreatedBy = user,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        }
        else
        {
            existing.DatasetKey = datasetKey;
            existing.Name = name;
            existing.Description = (description ?? "").Trim();
            existing.ExpressionJson = json;
            existing.Unit = (unit ?? "").Trim();
            existing.Decimals = Math.Clamp(decimals, 0, 6);
            existing.BlankAsZero = blankAsZero;
            existing.IsActive = isActive;
            existing.UpdatedAtUtc = now;
        }

        await _db.SaveChangesAsync();
        _cache = null;

        return (true, existing is null
            ? $"'{name}' saved. It is now a column on this dataset."
            : $"'{name}' updated.");
    }

    public async Task<(bool Ok, string Message)> DeleteAsync(int id)
    {
        var entity = await _db.CalculatedFields.FirstOrDefaultAsync(x => x.Id == id);
        if (entity is null) return (false, "That formula no longer exists.");

        _db.CalculatedFields.Remove(entity);
        await _db.SaveChangesAsync();
        _cache = null;

        return (true, $"'{entity.Name}' deleted. Visuals using it will fall back to no data for that field.");
    }

    // ------------------------------------------------------------------
    // Where is it actually used
    // ------------------------------------------------------------------

    /// <summary>
    /// Every saved visual that currently reads this column, and in what role.
    ///
    /// This is the check that matters after building a formula: a formula
    /// nothing references is a formula nobody is reading, and the usual way
    /// that happens is a visual still pointing at the raw column it was meant
    /// to replace.
    /// </summary>
    public async Task<List<CalculatedFieldUsage>> UsageAsync(CalculatedFieldEntity field)
    {
        var widgets = await _db.DashboardWidgets
            .AsNoTracking()
            .Where(x => x.DatasetKey == field.DatasetKey)
            .OrderBy(x => x.PageKey)
            .ThenBy(x => x.DisplayOrder)
            .ToListAsync();

        var result = new List<CalculatedFieldUsage>();

        foreach (var widget in widgets)
        {
            var roles = new List<string>();
            var type = (widget.WidgetType ?? "").Trim().ToLowerInvariant();

            if (Matches(widget.XField, field.Name))
                roles.Add(type == "table" ? "First column" : "X axis / grouping");

            if (SplitCsv(widget.YFieldsCsv).Any(x => Matches(x, field.Name)))
                roles.Add(type switch
                {
                    "card" => "Card value",
                    "table" => "Column",
                    _ => "Plotted value"
                });

            if (Matches(widget.FilterField, field.Name))
                roles.Add("Filter");

            // A card's own composed formula can name the column directly.
            var cardFormula = WidgetFormula.FromJson(widget.FormulaJson, widget.Aggregation);
            if (Matches(cardFormula.FieldA, field.Name) || Matches(cardFormula.FieldB, field.Name))
                roles.Add("Card calculation");

            if (roles.Count == 0) continue;

            result.Add(new CalculatedFieldUsage
            {
                WidgetId = widget.Id,
                Title = string.IsNullOrWhiteSpace(widget.Title) ? "(untitled visual)" : widget.Title,
                PageKey = string.IsNullOrWhiteSpace(widget.PageKey) ? "Dashboard" : widget.PageKey,
                Surface = DescribeSurface(type),
                Role = string.Join(", ", roles.Distinct())
            });
        }

        return result;
    }

    private static string DescribeSurface(string type) => type switch
    {
        "card" => "Card",
        "table" => "Table",
        "bar" => "Bar chart",
        "line" => "Line chart",
        "pie" => "Pie chart",
        "doughnut" => "Doughnut chart",
        "scatter" => "Scatter chart",
        _ => "Chart"
    };

    private static bool Matches(string? candidate, string name) =>
        !string.IsNullOrWhiteSpace(candidate) &&
        candidate.Trim().Equals(name, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> SplitCsv(string? csv) =>
        (csv ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0);
}
