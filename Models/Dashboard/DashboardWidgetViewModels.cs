using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Models.Dashboard;

public sealed class DashboardDesignerViewModel
{
    public string PageKey { get; set; } = "Dashboard";
    public int? EditingId { get; set; }
    public DashboardWidgetEntity? EditingWidget { get; set; }
    public List<DatasetInfo> Datasets { get; set; } = new();
    public List<DashboardWidgetEntity> Widgets { get; set; } = new();

    public List<DashboardPageOption> AvailablePages { get; set; } = new();
    public List<string> EditingPageKeys { get; set; } = new();
}

public sealed class DashboardPageOption
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class DashboardWidgetDataViewModel
{
    public DashboardWidgetEntity Widget { get; set; } = new();
    public List<string> Headers { get; set; } = new();
    public List<Dictionary<string, string>> Rows { get; set; } = new();
    public List<string> Labels { get; set; } = new();
    /// <summary>
    /// Series by name. Nullable values because an undefined point - a ratio
    /// with a zero denominator, or a legend value that has no rows in a group -
    /// is a gap in the line, not a zero. Chart.js draws a null as a break;
    /// a zero would draw a bar claiming the measure really was nil.
    /// </summary>
    public Dictionary<string, List<double?>> Series { get; set; } = new();
    public double? CardValue { get; set; }

    /// <summary>
    /// The calculation behind CardValue, written out - "SUM(resolved) ÷
    /// SUM(total) × 100". Shown under the figure so a number put in front of
    /// the committee can be traced instead of argued about. Empty for a plain
    /// single aggregation, where the caption would only repeat the label.
    /// </summary>
    public string CardFormula { get; set; } = "";

    /// <summary>Suffix on the displayed figure, e.g. "%".</summary>
    public string CardUnit { get; set; } = "";
    public string CardLabel { get; set; } = "";
    public bool CanManage { get; set; }
}

/// <summary>
/// How a card widget's number is worked out, and how that is written down.
///
/// The widget already supported a single aggregation over a single field -
/// sum, count, average, min, max - which covers "how many tickets" but not
/// "what share of them were resolved". Every question of the second kind
/// needs TWO fields, and there was no way to express one.
///
/// This adds the second operand and, just as importantly, a written form of
/// the calculation. A figure on a committee slide that nobody can trace is a
/// figure that gets argued about instead of acted on; SUM(resolved) / SUM(total)
/// settles it in one line.
///
/// Stored as JSON in a single column so the widget table keeps its shape and
/// a widget saved before this existed still loads - an absent or unreadable
/// value falls back to the widget's own Aggregation field.
/// </summary>
public sealed class WidgetFormula
{
    /// <summary>Aggregation applied to the first field: sum, count, average, min, max.</summary>
    public string AggregateA { get; set; } = "sum";

    /// <summary>Field the first aggregation runs over. Empty means the widget's YField.</summary>
    public string FieldA { get; set; } = "";

    /// <summary>
    /// What to do with the result. "none" leaves it as the single aggregation
    /// the widget always supported.
    /// </summary>
    public string Operator { get; set; } = "none";

    public string AggregateB { get; set; } = "sum";

    public string FieldB { get; set; } = "";

    /// <summary>Right-hand value for the constant operators.</summary>
    public double Constant { get; set; }

    /// <summary>Appended to the displayed result, e.g. "%" or "days".</summary>
    public string Unit { get; set; } = "";

    /// <summary>Decimal places on the displayed result.</summary>
    public int Decimals { get; set; } = 1;

    [JsonIgnore]
    public bool IsComposed => !string.Equals(Operator, "none", StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------
    // Operations
    // ------------------------------------------------------------------

    /// <summary>The operators offered in the builder, in the order shown.</summary>
    public static readonly (string Key, string Label, bool NeedsB, bool NeedsConstant)[] Operators =
    {
        ("none",        "Just the value",        false, false),
        ("divide",      "A divided by B",        true,  false),
        ("percent_of",  "A as a % of B",         true,  false),
        ("subtract",    "A minus B",             true,  false),
        ("add",         "A plus B",              true,  false),
        ("multiply",    "A times B",             true,  false),
        ("times_const", "A times a number",      false, true),
        ("div_const",   "A divided by a number", false, true),
        ("pct_const",   "A as a % of a number",  false, true)
    };

    public static readonly (string Key, string Label)[] Aggregates =
    {
        ("sum",     "Sum"),
        ("average", "Average"),
        ("count",   "Count"),
        ("min",     "Minimum"),
        ("max",     "Maximum")
    };

    /// <summary>
    /// Applies the operator. Returns null when the result is undefined rather
    /// than substituting zero - "no tickets" and "0% resolved" are different
    /// statements, and a card that prints 0% for an empty dataset is making
    /// the wrong one.
    /// </summary>
    public double? Apply(double? a, double? b)
    {
        if (a is null) return null;

        switch (Operator?.ToLowerInvariant())
        {
            case "divide":
                return b is null or 0 ? null : a / b;

            case "percent_of":
                return b is null or 0 ? null : a / b * 100;

            case "subtract":
                return b is null ? null : a - b;

            case "add":
                return b is null ? null : a + b;

            case "multiply":
                return b is null ? null : a * b;

            case "times_const":
                return a * Constant;

            case "div_const":
                return Constant == 0 ? null : a / Constant;

            case "pct_const":
                return Constant == 0 ? null : a / Constant * 100;

            default:
                return a;
        }
    }

    // ------------------------------------------------------------------
    // Writing it down
    // ------------------------------------------------------------------

    /// <summary>
    /// The calculation in words, e.g. "SUM(resolved) ÷ SUM(total) × 100".
    ///
    /// Field names are shown as they appear in the imported sheet rather than
    /// prettified: the reader's next move after questioning a number is to go
    /// and look at the column, and a renamed label makes that harder.
    /// </summary>
    public string Describe(string fallbackField)
    {
        var a = Term(AggregateA, string.IsNullOrWhiteSpace(FieldA) ? fallbackField : FieldA);

        return Operator?.ToLowerInvariant() switch
        {
            "divide" => $"{a} ÷ {Term(AggregateB, FieldB)}",
            "percent_of" => $"{a} ÷ {Term(AggregateB, FieldB)} × 100",
            "subtract" => $"{a} − {Term(AggregateB, FieldB)}",
            "add" => $"{a} + {Term(AggregateB, FieldB)}",
            "multiply" => $"{a} × {Term(AggregateB, FieldB)}",
            "times_const" => $"{a} × {Num(Constant)}",
            "div_const" => $"{a} ÷ {Num(Constant)}",
            "pct_const" => $"{a} ÷ {Num(Constant)} × 100",
            _ => a
        };
    }

    private static string Term(string aggregate, string field)
    {
        if (string.IsNullOrWhiteSpace(field)) return "—";

        var agg = (aggregate ?? "sum").ToLowerInvariant() switch
        {
            "average" => "AVG",
            "count" => "COUNT",
            "min" => "MIN",
            "max" => "MAX",
            _ => "SUM"
        };

        return $"{agg}({field})";
    }

    private static string Num(double v) =>
        v.ToString("0.##", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------
    // Storage
    // ------------------------------------------------------------------

    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>
    /// Reads a stored formula. Anything missing or unparseable falls back to
    /// the widget's existing Aggregation, so widgets saved before this feature
    /// keep working untouched.
    /// </summary>
    public static WidgetFormula FromJson(string? json, string fallbackAggregation)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<WidgetFormula>(json);
                if (parsed is not null) return parsed;
            }
            catch (JsonException)
            {
                // Fall through - a corrupt formula must not take the card with it.
            }
        }

        return new WidgetFormula
        {
            AggregateA = string.IsNullOrWhiteSpace(fallbackAggregation) ? "sum" : fallbackAggregation,
            Operator = "none"
        };
    }
}

// ======================================================================
// What each visual type actually needs
// ======================================================================

/// <summary>
/// One source of truth for how every visual type is configured.
///
/// Both builders - DashboardWidget/Builder and Dashboard/ChartBuilder -
/// used to hardcode their own rules and their own wording, and the two did
/// not agree: the Builder's JavaScript demanded an X field for a data table
/// while its own C# did not, a pie chart accepted several value fields and
/// drew one, and a card silently kept only the first of however many were
/// chosen. Every form also called both controls "X" and "Y" regardless of
/// type, which is wrong for four of the seven - a pie has slices, a table
/// has columns and a card has neither.
///
/// Reading the rules and the labels from here means a visual behaves and
/// reads the same everywhere it is built, and a new type is added once.
/// </summary>
public sealed class VisualTypeSpec
{
    public string Key { get; init; } = "bar";

    /// <summary>What the type is called in the picker.</summary>
    public string Name { get; init; } = "";

    // --- the grouping control (stored as XField) ---

    /// <summary>False hides the control entirely - a card has nothing to group by.</summary>
    public bool ShowGroup { get; init; } = true;

    public bool RequireGroup { get; init; } = true;

    public string GroupLabel { get; init; } = "X axis";

    public string GroupHint { get; init; } = "";

    // --- the value control (stored as YFieldsCsv) ---

    public bool RequireValue { get; init; } = true;

    /// <summary>
    /// False means one column only. Enforced rather than advised: a pie drawn
    /// from four selected columns renders one of them, and a saved row that
    /// lists the other three is a record of something the screen never showed.
    /// </summary>
    public bool MultipleValues { get; init; } = true;

    public string ValueLabel { get; init; } = "Y axis";

    public string ValueHint { get; init; } = "";

    /// <summary>False hides the aggregation picker - a table never aggregates.</summary>
    public bool UsesAggregation { get; init; } = true;

    /// <summary>
    /// Whether this type offers a Legend well. False where the idea has no
    /// meaning: on a pie the slices ARE the legend, and a table or card has
    /// no series to split.
    /// </summary>
    public bool AllowLegend { get; init; } = true;

    public string LegendLabel { get; init; } = "Legend - split into a series per value";

    public string LegendHint { get; init; } =
        "Optional. Splits the first measure into one series per distinct value in this column.";

    /// <summary>One line under the type picker, in the type's own vocabulary.</summary>
    public string Note { get; init; } = "";

    public static readonly IReadOnlyList<VisualTypeSpec> All =
    [
        new()
        {
            Key = "bar",
            Name = "Bar chart",
            GroupLabel = "X axis - group bars by",
            GroupHint = "One group of bars per distinct value in this column.",
            ValueLabel = "Y axis - bar height",
            ValueHint = "Pick one or more. Each becomes its own set of bars.",
            Note = "Needs both axes. Y columns must hold numbers unless the aggregation is Count."
        },
        new()
        {
            Key = "line",
            Name = "Line graph",
            GroupLabel = "X axis - points along the line",
            GroupHint = "One point per distinct value in this column, in the order they appear.",
            ValueLabel = "Y axis - point height",
            ValueHint = "Pick one or more. Each becomes its own line.",
            Note = "Needs both axes. Y columns must hold numbers unless the aggregation is Count."
        },
        new()
        {
            Key = "scatter",
            Name = "Scatter graph",
            GroupLabel = "X axis - must be a number column",
            // Not a style note. _DashboardWidget.cshtml parses the X label as a
            // number and falls back to the row position when it cannot, so a
            // text column here produces a chart that looks plotted and is not.
            GroupHint = "Read as a number. A text column falls back to the row position instead.",
            ValueLabel = "Y axis",
            ValueHint = "Pick one or more.",
            Note = "Needs both axes, and the X column has to be numeric."
        },
        new()
        {
            Key = "pie",
            Name = "Pie chart",
            GroupLabel = "Slices by",
            GroupHint = "One slice per distinct value in this column.",
            MultipleValues = false,
            AllowLegend = false,
            ValueLabel = "Slice size",
            ValueHint = "One column only - a pie shows a single measure.",
            Note = "A pie has no axes. It needs something to slice by and one measure to size the slices."
        },
        new()
        {
            Key = "doughnut",
            Name = "Doughnut chart",
            GroupLabel = "Slices by",
            GroupHint = "One slice per distinct value in this column.",
            MultipleValues = false,
            AllowLegend = false,
            ValueLabel = "Slice size",
            ValueHint = "One column only - a doughnut shows a single measure.",
            Note = "A doughnut has no axes. It needs something to slice by and one measure to size the slices."
        },
        new()
        {
            Key = "table",
            Name = "Data table",
            RequireGroup = false,
            GroupLabel = "First column",
            GroupHint = "Optional. Leave it empty to start with the columns below.",
            RequireValue = false,
            AllowLegend = false,
            ValueLabel = "Other columns",
            ValueHint = "Leave everything unselected to show every column in the dataset.",
            UsesAggregation = false,
            Note = "A table has no axes and never aggregates - these two controls just pick columns. Top N caps the rows."
        },
        new()
        {
            Key = "card",
            Name = "KPI card",
            ShowGroup = false,
            RequireGroup = false,
            MultipleValues = false,
            AllowLegend = false,
            ValueLabel = "Value",
            ValueHint = "One column only. The card shows a single number across every filtered row.",
            Note = "A card has no axes and no grouping - one number over the whole filtered set."
        }
    ];

    /// <summary>Anything unrecognised is treated as a bar chart, as it always was.</summary>
    public static VisualTypeSpec For(string? key)
    {
        var wanted = (key ?? "").Trim();

        return All.FirstOrDefault(x =>
            x.Key.Equals(wanted, StringComparison.OrdinalIgnoreCase)) ?? All[0];
    }

    /// <summary>The canonical key for a posted value.</summary>
    public static string Normalise(string? key) => For(key).Key;

    /// <summary>
    /// The whole table in the shape the builders' JavaScript reads, so the
    /// browser applies exactly the rules the server will enforce on save.
    /// </summary>
    public static string ToJson() => JsonSerializer.Serialize(
        All.ToDictionary(
            x => x.Key,
            x => new
            {
                name = x.Name,
                showGroup = x.ShowGroup,
                requireGroup = x.RequireGroup,
                groupLabel = x.GroupLabel,
                groupHint = x.GroupHint,
                requireValue = x.RequireValue,
                multipleValues = x.MultipleValues,
                valueLabel = x.ValueLabel,
                valueHint = x.ValueHint,
                usesAggregation = x.UsesAggregation,
                allowLegend = x.AllowLegend,
                legendLabel = x.LegendLabel,
                legendHint = x.LegendHint,
                note = x.Note
            }));
}

// ======================================================================
// A value field and how it is summarised
// ======================================================================

/// <summary>
/// One entry in the Values well: the column, and the aggregation applied to
/// that column alone.
///
/// The widget used to carry a single Aggregation for the whole visual, so
/// every value field was summarised the same way. "Sum of actual against
/// average of target" - an ordinary request - could not be expressed at all.
/// </summary>
public sealed class WidgetValueField
{
    public string Field { get; set; } = "";

    public string Aggregate { get; set; } = "sum";

    /// <summary>The aggregations offered, in the order shown.</summary>
    public static readonly (string Key, string Label)[] Aggregates =
    {
        ("sum",     "Sum"),
        ("average", "Average"),
        ("count",   "Count"),
        ("min",     "Minimum"),
        ("max",     "Maximum")
    };

    public static string Normalise(string? aggregate) =>
        Aggregates.Any(x => x.Key.Equals(aggregate ?? "", StringComparison.OrdinalIgnoreCase))
            ? aggregate!.Trim().ToLowerInvariant()
            : "sum";

    /// <summary>
    /// "Sum of ActualValue" - how the series is labelled on a chart and under
    /// a card. Naming it after the calculation rather than the bare column is
    /// what stops two series called "Value" from meaning different things.
    /// </summary>
    public string Describe()
    {
        var name = Aggregates.FirstOrDefault(x =>
            x.Key.Equals(Aggregate, StringComparison.OrdinalIgnoreCase)).Label ?? "Sum";

        return $"{name} of {Field}";
    }

    /// <summary>
    /// The widget's value fields. Falls back to YFieldsCsv + the single
    /// Aggregation when ValueFieldsJson is empty, so a widget saved before
    /// per-field aggregation existed behaves exactly as it did.
    /// </summary>
    public static List<WidgetValueField> FromWidget(DashboardWidgetEntity widget)
    {
        var parsed = Parse(widget.ValueFieldsJson);

        if (parsed.Count > 0)
            return parsed;

        var fallback = Normalise(widget.Aggregation);

        return [.. (widget.YFieldsCsv ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(field => new WidgetValueField { Field = field, Aggregate = fallback })];
    }

    public static List<WidgetValueField> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];

        try
        {
            var parsed = JsonSerializer.Deserialize<List<WidgetValueField>>(json);
            if (parsed is null) return [];

            return [.. parsed
                .Where(x => !string.IsNullOrWhiteSpace(x.Field))
                .Select(x => new WidgetValueField
                {
                    Field = x.Field.Trim(),
                    Aggregate = Normalise(x.Aggregate)
                })];
        }
        catch (JsonException)
        {
            // A corrupt well must not take the whole visual down - the caller
            // falls back to YFieldsCsv, which is still intact.
            return [];
        }
    }

    public static string ToJson(IEnumerable<WidgetValueField> fields) =>
        JsonSerializer.Serialize(fields);
}

// ======================================================================
// What an expanded visual says about itself
// ======================================================================

/// <summary>
/// One column a visual reads, and what it is doing there.
/// </summary>
public sealed class VisualVariable
{
    public string Name { get; set; } = "";

    /// <summary>"Grouping", "Value", "Legend", "Filter", "Column".</summary>
    public string Role { get; set; } = "";

    /// <summary>How it is summarised, where that applies - "Sum", "Count".</summary>
    public string How { get; set; } = "";

    /// <summary>
    /// Set when the column is a formula rather than imported data, and holds
    /// that formula written out. This is the relationship the reader most
    /// needs and is least likely to know: a figure can rest on a column that
    /// does not exist in the sheet at all.
    /// </summary>
    public string Derivation { get; set; } = "";
}

/// <summary>
/// The written account of a visual: the calculation, the columns behind it,
/// how they relate, and one sentence of plain English.
///
/// Built here rather than in the browser because only the server can see the
/// saved row and the calculated-column definitions - the browser has the
/// pixels and nothing else. Keeping the wording in one place also stops the
/// expanded view and the builder from describing the same visual differently.
/// </summary>
public sealed class VisualExplanation
{
    /// <summary>The calculation in one line, e.g. "Sum of ActualValue".</summary>
    public string Formula { get; set; } = "";

    /// <summary>
    /// What the numbers say - the total, the largest and smallest category,
    /// how the split falls, which way it is moving. Read off the data that was
    /// actually drawn, not from how the visual was configured.
    /// </summary>
    public List<string> Findings { get; set; } = new();

    /// <summary>How the columns relate - grouping, splitting, filtering.</summary>
    public string Relationship { get; set; } = "";

    public List<VisualVariable> Variables { get; set; } = new();

    /// <summary>Dataset and counts on one line.</summary>
    public string Data { get; set; } = "";

    /// <summary>Ownership and last save, on one line.</summary>
    public string Provenance { get; set; } = "";

    /// <summary>
    /// Builds the account. calculatedColumns maps a column name to the formula
    /// behind it, for the dataset this visual reads; pass an empty map when
    /// there are none.
    /// </summary>
    public static VisualExplanation For(
        DashboardWidgetDataViewModel model,
        IReadOnlyDictionary<string, string> calculatedColumns)
    {
        var widget = model.Widget;
        var spec = VisualTypeSpec.For(widget.WidgetType);
        var values = WidgetValueField.FromWidget(widget);
        var result = new VisualExplanation();

        string Derivation(string column) =>
            calculatedColumns.TryGetValue(column, out var expression) ? expression : "";

        // --- variables ---
        if (spec.ShowGroup && !string.IsNullOrWhiteSpace(widget.XField))
        {
            result.Variables.Add(new VisualVariable
            {
                Name = widget.XField,
                Role = spec.Key is "table" ? "First column" : spec.Key is "pie" or "doughnut" ? "Slices" : "Grouping",
                Derivation = Derivation(widget.XField)
            });
        }

        if (spec.AllowLegend && !string.IsNullOrWhiteSpace(widget.LegendField))
        {
            result.Variables.Add(new VisualVariable
            {
                Name = widget.LegendField,
                Role = "Legend",
                Derivation = Derivation(widget.LegendField)
            });
        }

        foreach (var value in values)
        {
            result.Variables.Add(new VisualVariable
            {
                Name = value.Field,
                Role = spec.Key switch
                {
                    "table" => "Column",
                    "card" => "Value",
                    "pie" or "doughnut" => "Slice size",
                    _ => "Value"
                },
                How = spec.UsesAggregation ? value.Describe().Split(" of ")[0] : "",
                Derivation = Derivation(value.Field)
            });
        }

        var hasFilter = !string.IsNullOrWhiteSpace(widget.FilterField)
                        && !string.IsNullOrWhiteSpace(widget.FilterValue);

        if (hasFilter)
        {
            result.Variables.Add(new VisualVariable
            {
                Name = widget.FilterField,
                Role = "Filter",
                How = $"{widget.FilterOperator} {widget.FilterValue}",
                Derivation = Derivation(widget.FilterField)
            });
        }

        // --- formula ---
        var firstValue = values.FirstOrDefault();

        result.Formula = !string.IsNullOrWhiteSpace(model.CardFormula)
            ? model.CardFormula + (string.IsNullOrWhiteSpace(model.CardUnit) ? "" : $" {model.CardUnit}")
            : spec.UsesAggregation && firstValue is not null
                ? string.Join(", ", values.Select(v => v.Describe()))
                : "None - rows are listed as they are";

        // --- what the data actually says ---
        //
        // The panel used to describe how the visual was built - grouped by
        // this, summarised that way. A reader standing in front of the chart
        // can already see that. What they cannot see is the total, which
        // category is largest, how lopsided the split is, or which way it is
        // moving, and those are the things someone asks about a number on a
        // slide. Construction is still reported, but underneath.
        var filterClause = hasFilter
            ? $", counting only rows where {widget.FilterField} {widget.FilterOperator} {widget.FilterValue}"
            : "";

        var topClause = widget.TopN > 0 ? $", limited to the top {widget.TopN}" : "";

        result.Relationship = spec.Key switch
        {
            "card" => $"One figure over every row{filterClause}.",
            "table" => $"Rows listed as they are{filterClause}{topClause}. Nothing is summarised.",
            "pie" or "doughnut" =>
                $"One slice per distinct {widget.XField}, sized by {result.Formula}{filterClause}{topClause}.",
            _ when !string.IsNullOrWhiteSpace(widget.LegendField) =>
                $"Grouped by {widget.XField}, split into a series per {widget.LegendField}{filterClause}{topClause}.",
            _ => $"Grouped by {widget.XField}{filterClause}{topClause}."
        };

        result.Findings = DescribeFindings(model, spec);

        var derived = result.Variables.Where(v => !string.IsNullOrWhiteSpace(v.Derivation)).ToList();

        if (derived.Count > 0)
        {
            // Worth saying outright. A reader who goes looking for one of these
            // columns in the source sheet will not find it there.
            result.Relationship += derived.Count == 1
                ? $" {derived[0].Name} is calculated, not imported."
                : $" {derived.Count} of these columns are calculated, not imported.";
        }

        // --- data and provenance ---
        // Every dataset, not just the first - a visual stacked over three
        // sheets that reported only one source was the single most misleading
        // line in the expanded view.
        var sources = widget.DatasetKeys();
        var parts = new List<string>
        {
            sources.Count > 1
                ? $"{string.Join(" + ", sources)} ({sources.Count} datasets combined)"
                : (sources.FirstOrDefault() ?? widget.DatasetKey)
        };

        if (model.Rows.Count > 0) parts.Add($"{model.Rows.Count:N0} rows shown");
        if (model.Labels.Count > 0) parts.Add($"{model.Labels.Count:N0} categories");
        if (model.Series.Count > 0) parts.Add($"{model.Series.Count} series");
        if (model.CardValue.HasValue) parts.Add($"result {model.CardValue.Value:N2}{model.CardUnit}");

        result.Data = string.Join(" \u00b7 ", parts);

        result.Provenance = string.Join(" \u00b7 ", new[]
        {
            widget.IsShared ? "Shared" : "Personal",
            string.IsNullOrWhiteSpace(widget.OwnerUserName) ? "" : $"built by {widget.OwnerUserName}",
            $"on {widget.PageKeysCsv}",
            $"saved {widget.UpdatedAtUtc:yyyy-MM-dd HH:mm} UTC"
        }.Where(x => !string.IsNullOrWhiteSpace(x)));

        return result;
    }

    /// <summary>
    /// Reads the drawn numbers and says what they show. Each line is a fact
    /// about the data, not about the configuration - a reader looking at the
    /// chart already knows it is a bar chart grouped by month.
    ///
    /// Everything here comes from model.Series and model.Labels, which are the
    /// values actually plotted after filtering and Top N. Recomputing from the
    /// raw rows would describe a different set of numbers than the one on
    /// screen, which is the one failure this panel cannot afford.
    /// </summary>
    /// Named DescribeFindings, not Findings: the property above already owns
    /// that name on this class, and a method cannot share it.
    private static List<string> DescribeFindings(
        DashboardWidgetDataViewModel model,
        VisualTypeSpec spec)
    {
        var lines = new List<string>();

        if (spec.Key == "card")
        {
            if (model.CardValue.HasValue)
            {
                lines.Add($"The figure is {model.CardValue.Value:N2}{model.CardUnit}"
                    + (string.IsNullOrWhiteSpace(model.CardLabel) ? "." : $" ({model.CardLabel})."));
            }

            return lines;
        }

        if (spec.Key == "table")
        {
            lines.Add($"{model.Rows.Count:N0} {(model.Rows.Count == 1 ? "row" : "rows")} "
                + $"across {model.Headers.Count} {(model.Headers.Count == 1 ? "column" : "columns")}.");
            return lines;
        }

        if (model.Labels.Count == 0 || model.Series.Count == 0)
        {
            lines.Add("Nothing was returned for this combination of fields and filter.");
            return lines;
        }

        // Totals per category, across every series drawn.
        var totals = Enumerable.Range(0, model.Labels.Count)
            .Select(index => model.Series.Values.Sum(values =>
                index < values.Count ? values[index] ?? 0 : 0))
            .ToList();

        var grand = totals.Sum();

        if (grand != 0)
        {
            var unit = string.IsNullOrWhiteSpace(model.CardUnit) ? "" : model.CardUnit;
            lines.Add($"Total across all {model.Labels.Count} "
                + $"{(model.Labels.Count == 1 ? "category" : "categories")}: {grand:N2}{unit}.");

            var topIndex = totals.IndexOf(totals.Max());
            var share = grand == 0 ? 0 : totals[topIndex] / grand * 100;

            lines.Add($"Largest is {model.Labels[topIndex]} at {totals[topIndex]:N2}{unit}"
                + $" - {share:N1}% of the whole.");

            if (model.Labels.Count > 1)
            {
                var lowIndex = totals.IndexOf(totals.Min());
                lines.Add($"Smallest is {model.Labels[lowIndex]} at {totals[lowIndex]:N2}{unit}.");
            }
        }

        // Direction, but only where reading left to right means something. On
        // a pie the categories have no order, so "rising" would be an artefact
        // of whatever order the rows happened to arrive in.
        if (spec.Key is "line" or "bar" && totals.Count >= 3)
        {
            var firstHalf = totals.Take(totals.Count / 2).Average();
            var lastHalf = totals.Skip((totals.Count + 1) / 2).Average();

            if (firstHalf != 0)
            {
                var change = (lastHalf - firstHalf) / Math.Abs(firstHalf) * 100;

                if (Math.Abs(change) >= 5)
                {
                    lines.Add($"Reading left to right it is {(change > 0 ? "rising" : "falling")}"
                        + $" - the later half averages {Math.Abs(change):N0}% "
                        + $"{(change > 0 ? "above" : "below")} the earlier half.");
                }
                else
                {
                    lines.Add("Reading left to right it is broadly flat.");
                }
            }
        }

        // Where a series is missing a point entirely, say so - a gap in a line
        // is easy to miss and means "nothing reported", not "zero".
        var gaps = model.Series.Sum(pair => pair.Value.Count(v => v is null));
        if (gaps > 0)
        {
            lines.Add($"{gaps} {(gaps == 1 ? "point has" : "points have")} no value at all "
                + "and are drawn as gaps, not zeroes.");
        }

        if (model.Series.Count > 1)
        {
            var biggest = model.Series
                .OrderByDescending(pair => pair.Value.Sum(v => v ?? 0))
                .First();

            lines.Add($"Of the {model.Series.Count} series, {biggest.Key} is the largest overall.");
        }

        return lines;
    }

}
