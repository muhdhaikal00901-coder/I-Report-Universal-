using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MIS.KPI.Models.Data;

public sealed class DatasetInfo
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";

    /// <summary>Original Excel tab name; empty for a typed table.</summary>
    public string SheetName { get; set; } = "";

    /// <summary>When the sheet was imported; the default date for a typed table.</summary>
    public DateTime ImportedAtUtc { get; set; }

    public string Source { get; set; } = "Known";
    public int RowCount { get; set; }
}

public sealed class DatasetData
{
    public List<string> Headers { get; set; } = new();
    public List<Dictionary<string, string>> Rows { get; set; } = new();
}

// ======================================================================
// Calculated fields (Data Explorer > Formulas tab)
// ======================================================================

/// <summary>
/// A formula saved against one dataset, stored once and evaluated row by row
/// every time that dataset is read.
///
/// This is deliberately NOT a property of a widget. WidgetFormula (see
/// Models/Dashboard/DashboardWidgetViewModels.cs) belongs to a single card and
/// cannot be reused: build the same "% resolved" twice and you get two
/// definitions that drift apart, and the chart next to the card has no way to
/// reference either of them. A calculated field is defined once in Data
/// Explorer and surfaces as an ordinary column, so every X-axis picker, value
/// picker, filter, table column and card value sees it without any of those
/// screens knowing it exists.
/// </summary>
public sealed class CalculatedFieldEntity
{
    [Key]
    public int Id { get; set; }

    /// <summary>Dataset this belongs to - the same key DataCatalogService uses.</summary>
    [MaxLength(150)]
    public string DatasetKey { get; set; } = "";

    /// <summary>
    /// Column name the formula appears under. Commas are rejected at save
    /// time: widgets store their value fields as one comma-joined string
    /// (DashboardWidgetEntity.YFieldsCsv), so a comma in a column name would
    /// split into two fields that match nothing - the same fault that had to
    /// be fixed in DynamicSheetImportService's OriginalHeadersCsv.
    /// </summary>
    [MaxLength(150)]
    public string Name { get; set; } = "";

    [MaxLength(300)]
    public string Description { get; set; } = "";

    /// <summary>Serialised <see cref="CalculatedFieldExpression"/>.</summary>
    [MaxLength(4000)]
    public string ExpressionJson { get; set; } = "";

    /// <summary>
    /// Shown next to the name in the formula list and on a card. It is NOT
    /// written into the cell: the cell has to stay a plain number so that
    /// SUM, AVG, MIN and MAX over this column keep working downstream.
    /// </summary>
    [MaxLength(20)]
    public string Unit { get; set; } = "";

    public int Decimals { get; set; } = 2;

    /// <summary>
    /// When true a blank or non-numeric cell counts as 0 instead of making
    /// the whole row blank. Off by default: "no value recorded" and "zero"
    /// are different statements, and a KPI that quietly reads the first as
    /// the second understates every rate it appears in.
    /// </summary>
    public bool BlankAsZero { get; set; }

    public bool IsActive { get; set; } = true;

    [MaxLength(100)]
    public string CreatedBy { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>One side of an operation: a column, or a fixed number.</summary>
public sealed class CalculatedFieldOperand
{
    /// <summary>"field" or "number".</summary>
    public string Kind { get; set; } = "field";

    public string Field { get; set; } = "";

    public double Number { get; set; }

    [JsonIgnore]
    public bool IsNumber =>
        string.Equals(Kind, "number", StringComparison.OrdinalIgnoreCase);
}

/// <summary>An operator and the operand it applies.</summary>
public sealed class CalculatedFieldStep
{
    public string Operator { get; set; } = "add";

    public CalculatedFieldOperand Operand { get; set; } = new();
}

/// <summary>
/// The formula itself: a starting operand followed by any number of
/// operator/operand steps.
///
/// Steps are applied strictly left to right, with no operator precedence.
/// That is a decision, not an oversight. The people writing these formulas
/// are reading a KPI definition off a sheet, not writing algebra, and silent
/// precedence is exactly where a mis-stated KPI hides: "a + b / c" meaning
/// two different things depending on who reads it is worse than a rule that
/// is stated once and is always true. Describe() prints the order back so
/// the reader can check it.
/// </summary>
public sealed class CalculatedFieldExpression
{
    public CalculatedFieldOperand First { get; set; } = new();

    public List<CalculatedFieldStep> Steps { get; set; } = new();

    // ------------------------------------------------------------------
    // Operations offered in the builder, in the order shown
    // ------------------------------------------------------------------

    public static readonly (string Key, string Label, string Symbol)[] Operators =
    {
        ("add",        "plus",            "+"),
        ("subtract",   "minus",           "\u2212"),
        ("multiply",   "times",           "\u00D7"),
        ("divide",     "divided by",      "\u00F7"),
        ("percent_of", "as a % of",       "\u00F7"),
        ("min",        "whichever is lower",  "MIN"),
        ("max",        "whichever is higher", "MAX")
    };

    public static bool IsKnownOperator(string? op) =>
        Operators.Any(x => x.Key.Equals(op ?? "", StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------
    // Evaluation
    // ------------------------------------------------------------------

    /// <summary>
    /// Works the formula out for one row. Returns null when the answer is
    /// undefined - a missing input, or a divide by zero - so the cell is left
    /// blank rather than filled with a zero nobody typed.
    /// </summary>
    public double? Evaluate(IDictionary<string, string> row, bool blankAsZero)
    {
        var value = Resolve(First, row, blankAsZero);
        if (value is null) return null;

        foreach (var step in Steps)
        {
            var right = Resolve(step.Operand, row, blankAsZero);
            if (right is null) return null;

            value = Combine(value.Value, step.Operator, right.Value);
            if (value is null) return null;
        }

        return value;
    }

    private static double? Combine(double left, string? op, double right)
    {
        return (op ?? "").ToLowerInvariant() switch
        {
            "add" => left + right,
            "subtract" => left - right,
            "multiply" => left * right,
            "divide" => right == 0 ? null : left / right,
            "percent_of" => right == 0 ? null : left / right * 100,
            "min" => Math.Min(left, right),
            "max" => Math.Max(left, right),
            _ => null
        };
    }

    private static double? Resolve(
        CalculatedFieldOperand? operand,
        IDictionary<string, string> row,
        bool blankAsZero)
    {
        if (operand is null) return null;

        if (operand.IsNumber) return operand.Number;

        if (string.IsNullOrWhiteSpace(operand.Field)) return null;

        var raw = ReadCell(row, operand.Field);

        return TryParseNumber(raw, out var number)
            ? number
            : blankAsZero ? 0 : null;
    }

    /// <summary>
    /// Case-insensitive cell read. Rows arrive from several importers and the
    /// casing of a header is not something a formula should have to match.
    /// </summary>
    private static string ReadCell(IDictionary<string, string> row, string field)
    {
        if (row.TryGetValue(field, out var direct)) return direct ?? "";

        foreach (var pair in row)
        {
            if (pair.Key.Equals(field, StringComparison.OrdinalIgnoreCase))
                return pair.Value ?? "";
        }

        return "";
    }

    /// <summary>
    /// Same cleaning as DashboardWidgetService.TryParseNumber, so a value that
    /// a widget would aggregate is a value a formula can read.
    /// </summary>
    public static bool TryParseNumber(string? value, out double number)
    {
        var cleaned = (value ?? "")
            .Trim()
            .Replace(",", "")
            .Replace("%", "");

        return double.TryParse(
            cleaned,
            NumberStyles.Any,
            CultureInfo.InvariantCulture,
            out number);
    }

    // ------------------------------------------------------------------
    // Writing it down
    // ------------------------------------------------------------------

    /// <summary>
    /// The formula in words, e.g. "[Resolved] ÷ [Total] × 100". Column names
    /// are printed exactly as they appear in the sheet: the reader's next move
    /// after questioning a number is to go and look at the column, and a
    /// prettified label makes that harder.
    /// </summary>
    public string Describe()
    {
        var text = Print(First);

        foreach (var step in Steps)
        {
            var op = (step.Operator ?? "").ToLowerInvariant();
            var right = Print(step.Operand);

            text = op switch
            {
                "add" => $"{text} + {right}",
                "subtract" => $"{text} \u2212 {right}",
                "multiply" => $"{text} \u00D7 {right}",
                "divide" => $"{text} \u00F7 {right}",
                "percent_of" => $"{text} \u00F7 {right} \u00D7 100",
                "min" => $"MIN({text}, {right})",
                "max" => $"MAX({text}, {right})",
                _ => text
            };
        }

        return text;
    }

    private static string Print(CalculatedFieldOperand? operand)
    {
        if (operand is null) return "\u2014";

        if (operand.IsNumber)
            return operand.Number.ToString("0.####", CultureInfo.InvariantCulture);

        return string.IsNullOrWhiteSpace(operand.Field)
            ? "\u2014"
            : $"[{operand.Field}]";
    }

    /// <summary>Every column this formula reads, for the usage check.</summary>
    public IEnumerable<string> ReferencedFields()
    {
        if (!First.IsNumber && !string.IsNullOrWhiteSpace(First.Field))
            yield return First.Field;

        foreach (var step in Steps)
        {
            if (step.Operand is not null &&
                !step.Operand.IsNumber &&
                !string.IsNullOrWhiteSpace(step.Operand.Field))
            {
                yield return step.Operand.Field;
            }
        }
    }

    // ------------------------------------------------------------------
    // Storage
    // ------------------------------------------------------------------

    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>
    /// Reads a stored formula. Returns null on anything unreadable so the
    /// caller skips that one column instead of taking the whole dataset down
    /// with it.
    /// </summary>
    public static CalculatedFieldExpression? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            return JsonSerializer.Deserialize<CalculatedFieldExpression>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>One place a calculated field is currently being used.</summary>
public sealed class CalculatedFieldUsage
{
    /// <summary>"Card", "Table", "Bar chart", ...</summary>
    public string Surface { get; set; } = "";

    public string Title { get; set; } = "";

    public string PageKey { get; set; } = "";

    public int WidgetId { get; set; }

    /// <summary>Where in that widget it is used - "Value", "X axis", "Filter".</summary>
    public string Role { get; set; } = "";
}
