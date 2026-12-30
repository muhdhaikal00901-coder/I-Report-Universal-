using MIS.KPI.Data;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Services.Dashboards;

public sealed class DashboardWidgetService(
    AppDbContext db,
    DataCatalogService catalog)
{
    private readonly AppDbContext _db = db;
    private readonly DataCatalogService _catalog = catalog;

    public async Task<DashboardWidgetDataViewModel> BuildAsync(
        DashboardWidgetEntity widget)
    {
        // ReadManyAsync, not ReadAsync: a visual can be pointed at several
        // datasets, which are stacked into one table with a "Dataset" column
        // naming each row's source. A visual with one dataset reads exactly
        // as it always did.
        var data = await _catalog.ReadManyAsync(widget.DatasetKeys());

        ArgumentNullException.ThrowIfNull(data, nameof(data));

        var filteredRows = ApplyFilter(data.Rows, widget);
        var type = NormalizeWidgetType(widget.WidgetType);

        if (type == "table")
            return BuildTable(widget, filteredRows);

        if (type == "card")
            return BuildCard(widget, filteredRows);

        return BuildChart(widget, filteredRows);
    }

    private async Task<List<DashboardWidgetEntity>> LoadWidgetsAsync(
        string pageKey,
        string username,
        bool isAdmin)
    {
        return await _db.DashboardWidgets
            .AsNoTracking()
            .Where(x => x.PageKey == pageKey)
            .Where(x =>
            x.PageKey == pageKey ||
            x.PageKeysCsv == pageKey ||
            x.PageKeysCsv.StartsWith(pageKey + ",") ||
            x.PageKeysCsv.EndsWith("," + pageKey) ||
            x.PageKeysCsv.Contains("," + pageKey + ","))
            .OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.Id)
            .ToListAsync();
    }

    public async Task<List<DashboardWidgetEntity>> GetWidgetsAsync(
        string pageKey,
        string username,
        bool isAdmin)
    {
        return await LoadWidgetsAsync(pageKey, username, isAdmin);
    }

    private static DashboardWidgetDataViewModel BuildTable(
        DashboardWidgetEntity widget,
        List<Dictionary<string, string>> rows)
    {
        var requestedFields = WidgetValueField.FromWidget(widget)
            .Select(x => x.Field)
            .ToList();

        if (!string.IsNullOrWhiteSpace(widget.XField))
            requestedFields.Insert(0, widget.XField);

        var fields = requestedFields
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(field => rows.Any(row =>
                row.Keys.Any(key => key.Equals(field, StringComparison.OrdinalIgnoreCase))))
            .ToList();

        if (fields.Count == 0 && rows.Count > 0)
            fields = [.. rows[0].Keys];

        var output = rows
            .Take(widget.TopN > 0 ? widget.TopN : rows.Count)
            .Select(row => fields.ToDictionary(
                field => field,
                field => GetValue(row, field)))
            .ToList();

        return new DashboardWidgetDataViewModel
        {
            Widget = widget,
            Headers = fields,
            Rows = output
        };
    }

    private static DashboardWidgetDataViewModel BuildCard(
        DashboardWidgetEntity widget,
        List<Dictionary<string, string>> rows)
    {
        // A card shows one measure, so it reads the first entry in the Values
        // well and uses that entry's own aggregation rather than the visual's.
        var valueField = WidgetValueField.FromWidget(widget).FirstOrDefault();
        var field = valueField?.Field;
        var aggregation = valueField?.Aggregate ?? widget.Aggregation;

        if (string.IsNullOrWhiteSpace(field))
        {
            return new DashboardWidgetDataViewModel
            {
                Widget = widget,
                CardLabel = widget.Title,
                CardValue = rows.Count
            };
        }

        if (aggregation.Equals("count", StringComparison.OrdinalIgnoreCase))
        {
            var count = rows.Count(row =>
                !string.IsNullOrWhiteSpace(GetValue(row, field)));

            return new DashboardWidgetDataViewModel
            {
                Widget = widget,
                CardLabel = valueField?.Describe() ?? field,
                CardValue = count
            };
        }

        // A composed formula (see WidgetFormula) can reference a second field,
        // which the single-aggregation path above cannot express. Widgets with
        // no stored formula get one built from their Aggregation, so this
        // branch produces exactly the old result for them.
        var formula = WidgetFormula.FromJson(widget.FormulaJson, aggregation);

        var valueA = AggregateField(rows, string.IsNullOrWhiteSpace(formula.FieldA) ? field : formula.FieldA,
                                    formula.AggregateA);

        double? valueB = null;
        if (formula.IsComposed && !string.IsNullOrWhiteSpace(formula.FieldB))
        {
            valueB = AggregateField(rows, formula.FieldB, formula.AggregateB);
        }

        return new DashboardWidgetDataViewModel
        {
            Widget = widget,
            // Named after the calculation, not the bare column - "Sum of
            // Tickets" and "Average of Tickets" are different figures and a
            // card labelled only "Tickets" does not say which it is.
            CardLabel = formula.IsComposed ? field : (valueField?.Describe() ?? field),
            CardValue = formula.Apply(valueA, valueB),
            // Only shown when the calculation is worth explaining. On a plain
            // sum the caption would just repeat the label underneath it.
            CardFormula = formula.IsComposed ? formula.Describe(field) : "",
            CardUnit = formula.Unit ?? ""
        };
    }

    /// <summary>
    /// One aggregation over one column. "count" counts populated cells rather
    /// than parseable numbers - counting a text column is a reasonable thing
    /// to ask for, and the numeric path would silently return zero for it.
    /// </summary>
    private static double? AggregateField(
        List<Dictionary<string, string>> rows,
        string field,
        string aggregation)
    {
        if (string.IsNullOrWhiteSpace(field)) return null;

        if (string.Equals(aggregation, "count", StringComparison.OrdinalIgnoreCase))
        {
            return rows.Count(row => !string.IsNullOrWhiteSpace(GetValue(row, field)));
        }

        var numbers = rows
            .Select(row => TryGetNumber(row, field, out var value) ? (double?)value : null)
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .ToList();

        return Aggregate(numbers, aggregation);
    }

    private static DashboardWidgetDataViewModel BuildChart(
        DashboardWidgetEntity widget,
        List<Dictionary<string, string>> rows)
    {
        var xField = widget.XField;
        var valueFields = WidgetValueField.FromWidget(widget);

        if (string.IsNullOrWhiteSpace(xField) || valueFields.Count == 0)
            throw new InvalidOperationException(
                "A chart requires an X field and at least one value field.");

        var groups = rows
            .GroupBy(row => GetValue(row, xField))
            .Select(group => new
            {
                Label = string.IsNullOrWhiteSpace(group.Key)
                    ? "(Blank)"
                    : group.Key,
                Rows = group.ToList()
            })
            .ToList();

        // A line graph asserts a sequence, so it cannot be left in whatever
        // order the sheet happened to be saved in - a month that was typed in
        // late used to appear at the end of the line, with the line running
        // backwards to reach it. Bars and pies are categories, not sequences,
        // and are deliberately left alone.
        if (widget.WidgetType.Equals("line", StringComparison.OrdinalIgnoreCase))
            groups = OrderForSequence(groups, x => x.Label);

        var labels = groups.Select(x => x.Label).ToList();
        var series = new Dictionary<string, List<double?>>();

        var formula = WidgetFormula.FromJson(widget.FormulaJson, valueFields[0].Aggregate);
        var legendField = (widget.LegendField ?? "").Trim();

        // Rank by the first series, which is what charts saved before any of
        // this were ranked by. Reset below for the legend case, where "the
        // first series" would be an arbitrary legend value.
        var rankBySum = false;

        if (formula.IsComposed)
        {
            // A composed calculation (SUM(a) / SUM(b)) produces one number per
            // group, so it is one series whatever is in the Values well. Named
            // after the calculation so the legend states what is plotted.
            var fieldA = string.IsNullOrWhiteSpace(formula.FieldA)
                ? valueFields[0].Field
                : formula.FieldA;

            List<double?> values = [];

            foreach (var group in groups)
            {
                var valueA = AggregateField(group.Rows, fieldA, formula.AggregateA);

                double? valueB = string.IsNullOrWhiteSpace(formula.FieldB)
                    ? null
                    : AggregateField(group.Rows, formula.FieldB, formula.AggregateB);

                // Left null rather than zeroed. An undefined ratio is a gap,
                // and Chart.js draws a gap; a zero would draw a bar claiming
                // the measure was nil for that month.
                values.Add(formula.Apply(valueA, valueB));
            }

            series[formula.Describe(valueFields[0].Field)] = values;
        }
        else if (!string.IsNullOrWhiteSpace(legendField))
        {
            // Legend: one measure, split into a series per distinct value of
            // the legend column. This is the "revenue by month, split by
            // region" shape - previously only expressible by adding one value
            // field per region by hand, and re-editing the visual whenever a
            // region appeared.
            var measure = valueFields[0];

            var legendValues = rows
                .Select(row => GetValue(row, legendField))
                .Select(value => string.IsNullOrWhiteSpace(value) ? "(Blank)" : value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var legendValue in legendValues)
            {
                List<double?> values = [];

                foreach (var group in groups)
                {
                    var slice = group.Rows
                        .Where(row =>
                        {
                            var actual = GetValue(row, legendField);
                            if (string.IsNullOrWhiteSpace(actual)) actual = "(Blank)";
                            return actual.Equals(legendValue, StringComparison.OrdinalIgnoreCase);
                        })
                        .ToList();

                    // A group with no rows for this legend value is a genuine
                    // gap, not a zero - that region simply did not report that
                    // month, and a zero bar would say it reported nothing.
                    values.Add(slice.Count == 0
                        ? null
                        : AggregateField(slice, measure.Field, measure.Aggregate));
                }

                series[legendValue] = values;
            }

            rankBySum = true;
        }
        else
        {
            foreach (var valueField in valueFields)
            {
                List<double?> values = [];

                foreach (var group in groups)
                {
                    // Each field carries its own aggregation now, so one chart
                    // can plot a sum beside an average.
                    var value = AggregateField(group.Rows, valueField.Field, valueField.Aggregate);

                    // A group with nothing to measure is a GAP, not a zero -
                    // the same rule the legend path has always used. A zero
                    // bar claims the measure really was nil that month, which
                    // is a different and usually false statement.
                    values.Add(value);
                }

                series[valueField.Describe()] = values;
            }
        }

        if (widget.TopN > 0 && labels.Count > widget.TopN)
        {
            var keys = series.Keys.ToList();

            var ranking = Enumerable.Range(0, labels.Count)
                .OrderByDescending(index => rankBySum
                    ? keys.Sum(key => series[key][index] ?? 0)
                    : series[keys[0]][index] ?? double.MinValue)
                .Take(widget.TopN)
                .ToList();

            labels = [.. ranking.Select(index => labels[index])];

            foreach (var key in keys)
                series[key] = [.. ranking.Select(index => series[key][index])];
        }

        return new DashboardWidgetDataViewModel
        {
            Widget = widget,
            Labels = labels,
            Series = series
        };
    }

    /// <summary>
    /// Puts a line graph's points in the order they actually belong in.
    ///
    /// Only reorders when EVERY label can be read the same way - all dates,
    /// or all numbers. A mixed set is left exactly as it came, because a
    /// partial sort scrambles a sequence rather than fixing it.
    ///
    /// Bare month names ("Apr", "May") are deliberately NOT reordered: the
    /// fiscal year here starts in April, so sorting them by calendar month
    /// would move Jan-Mar to the front and break every fiscal-year chart in
    /// the application. A label carrying a year is safe and is sorted.
    /// </summary>
    private static List<T> OrderForSequence<T>(List<T> items, Func<T, string> label)
    {
        if (items.Count < 3) return items;

        var labels = items.Select(label).ToList();

        if (labels.All(x => TryReadDate(x, out _)))
        {
            return [.. items.OrderBy(x => { TryReadDate(label(x), out var d); return d; })];
        }

        if (labels.All(x => TryParseNumber(x, out _)))
        {
            return [.. items.OrderBy(x => { TryParseNumber(label(x), out var n); return n; })];
        }

        return items;
    }

    // Accepts what these workbooks actually contain. A bare month name is
    // rejected on purpose - see OrderForSequence.
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yyyy", "d/M/yyyy", "MM/dd/yyyy",
        "yyyy-MM", "yyyy/MM", "MM/yyyy", "M/yyyy",
        "MMM yyyy", "MMM-yyyy", "MMMM yyyy", "MMM yy", "MMM-yy"
    ];

    private static bool TryReadDate(string value, out DateTime date)
    {
        date = default;

        var text = (value ?? "").Trim();
        if (text.Length < 6) return false;      // too short to carry a year

        if (DateTime.TryParseExact(
                text, DateFormats,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out date))
            return true;

        return DateTime.TryParse(
            text,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out date);
    }

    private static List<Dictionary<string, string>> ApplyFilter(
        IEnumerable<Dictionary<string, string>> rows,
        DashboardWidgetEntity widget)
    {
        if (string.IsNullOrWhiteSpace(widget.FilterField) ||
            string.IsNullOrWhiteSpace(widget.FilterValue))
        {
            return [.. rows];
        }

        return [..rows
            .Where(row => MatchesFilter(row, widget))];

    }

    private static bool MatchesFilter(
        Dictionary<string, string> row,
        DashboardWidgetEntity widget)
    {
        var actual = GetValue(row, widget.FilterField);
        var expected = widget.FilterValue.Trim();
        var op = widget.FilterOperator.Trim().ToLowerInvariant();

        if (op == "contains")
            return actual.Contains(expected, StringComparison.OrdinalIgnoreCase);

        if (op == "equals")
            return actual.Equals(expected, StringComparison.OrdinalIgnoreCase);

        if (TryParseNumber(actual, out var actualNumber) &&
            TryParseNumber(expected, out var expectedNumber))
        {
            return op switch
            {
                ">" => actualNumber > expectedNumber,
                ">=" => actualNumber >= expectedNumber,
                "<" => actualNumber < expectedNumber,
                "<=" => actualNumber <= expectedNumber,
                _ => actual.Equals(expected, StringComparison.OrdinalIgnoreCase)
            };
        }

        return false;
    }

    private static double? Aggregate(
        List<double> values,
        string aggregation)
    {
        if (values.Count == 0)
            return null;

        return aggregation.ToLowerInvariant() switch
        {
            "count" => values.Count,
            "average" or "avg" => values.Average(),
            "min" => values.Min(),
            "max" => values.Max(),
            _ => values.Sum()
        };
    }

    private static string NormalizeWidgetType(string value)
    {
        var type = value.Trim().ToLowerInvariant();

        return type switch
        {
            "bar" => "bar",
            "line" => "line",
            "pie" => "pie",
            "doughnut" => "doughnut",
            "scatter" => "scatter",
            "table" => "table",
            "card" => "card",
            _ => "bar"
        };
    }

    private static string GetValue(
        Dictionary<string, string> row,
        string field)
    {
        var pair = row.FirstOrDefault(x =>
            x.Key.Equals(field, StringComparison.OrdinalIgnoreCase));

        return pair.Value ?? "";
    }

    private static bool TryGetNumber(
        Dictionary<string, string> row,
        string field,
        out double value)
    {
        return TryParseNumber(GetValue(row, field), out value);
    }

    /// <summary>
    /// Turns a cell into a number, or says it is not one.
    ///
    /// Kept deliberately identical to the num() helper in
    /// wwwroot/js/analytics/report-analytics.js. The two used to disagree -
    /// that one stripped a leading "RM", this one did not - so a cell reading
    /// "RM 1,234" would sort and shade correctly inside a table while
    /// contributing NOTHING to the KPI card or chart built on the very same
    /// column, and a numeric filter such as "Budget &gt; 0" would quietly
    /// discard every row of that column and render an empty visual.
    ///
    /// Anything this method rejects is skipped by the aggregations, never
    /// treated as zero - see AggregateField.
    /// </summary>
    private static bool TryParseNumber(string value, out double number)
    {
        number = 0;

        var cleaned = (value ?? "").Trim();
        if (cleaned.Length == 0) return false;

        // A currency marker on either side. Ringgit first because that is what
        // the workbooks actually carry; the rest are here so an imported sheet
        // from somewhere else behaves the same way.
        cleaned = Currency.Replace(cleaned, "");

        cleaned = cleaned
            .Replace(",", "")
            .Replace("%", "")
            .Replace("\u00a0", "")   // non-breaking space, common in pasted Excel cells
            .Replace(" ", "")
            .Trim();

        if (cleaned.Length == 0) return false;

        return double.TryParse(
            cleaned,
            System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture,
            out number);
    }

    private static readonly System.Text.RegularExpressions.Regex Currency =
        new(@"^(RM|MYR|USD|SGD|S\$|\$|\u20AC|\u00A3|\u00A5)\s*|\s*(RM|MYR|USD|SGD)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase
            | System.Text.RegularExpressions.RegexOptions.Compiled);
}
