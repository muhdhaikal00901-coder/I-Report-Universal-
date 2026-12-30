using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Dashboard;

public sealed class DashboardWidgetEntity
{
    [Key]
    public int Id { get; set; }

    [MaxLength(100)]
    public string PageKey { get; set; } = "Dashboard";

    [MaxLength(1000)]
    public string PageKeysCsv { get; set; } = "Dashboard";

    [MaxLength(200)]
    public string Title { get; set; } = "";

    [MaxLength(40)]
    public string WidgetType { get; set; } = "bar";

    /// <summary>
    /// The FIRST dataset the visual reads. Kept as its own column because
    /// everything written before multi-dataset visuals existed reads it, and
    /// because the calculated-field definitions are looked up per dataset.
    /// </summary>
    [MaxLength(150)]
    public string DatasetKey { get; set; } = "";

    /// <summary>
    /// Every dataset the visual reads, comma-separated - the same shape as
    /// PageKeysCsv, and for the same reason: one visual over several sources.
    ///
    /// More than one means the rows are STACKED (appended), the columns are
    /// the union of all of them, and a synthetic "Dataset" column says which
    /// source each row came from, so it can be used as an axis or a legend to
    /// compare one sheet against another. A row from a dataset that lacks one
    /// of the union's columns gets an empty cell there, not a missing key.
    ///
    /// Empty means "read DatasetKey alone", so every widget saved before this
    /// column existed behaves exactly as it did.
    /// </summary>
    [MaxLength(2000)]
    public string DatasetKeysCsv { get; set; } = "";

    [MaxLength(200)]
    public string XField { get; set; } = "";

    [MaxLength(1000)]
    public string YFieldsCsv { get; set; } = "";

    /// <summary>
    /// The visual's single aggregation. Superseded by ValueFieldsJson, which
    /// carries one per field, but kept because every widget saved before that
    /// existed has only this - WidgetValueField.FromWidget falls back to it.
    /// </summary>
    [MaxLength(30)]
    public string Aggregation { get; set; } = "sum";

    /// <summary>
    /// The value fields with their own aggregations, as JSON:
    /// [{"field":"ActualValue","aggregate":"sum"},{"field":"Target","aggregate":"average"}]
    ///
    /// One aggregation for the whole visual could not express "sum of actual
    /// against average of target", which is an ordinary thing to want and the
    /// first thing anyone used to Power BI reaches for. Empty means "read
    /// YFieldsCsv and apply Aggregation to all of them", so nothing saved
    /// before this column existed changes.
    /// </summary>
    [MaxLength(2000)]
    public string ValueFieldsJson { get; set; } = "";

    /// <summary>
    /// Splits one measure into a series per distinct value of this column -
    /// Power BI's Legend well. "Revenue by month, split by region" needs it;
    /// without it the only way to express that was one value field per region,
    /// which means editing the visual every time a region is added.
    ///
    /// Empty = no split. Ignored by pie, doughnut, table and card, where the
    /// idea has no meaning (see VisualTypeSpec.AllowLegend).
    /// </summary>
    [MaxLength(200)]
    public string LegendField { get; set; } = "";

    /// <summary>
    /// Optional composed calculation (see WidgetFormula), stored as JSON.
    ///
    /// Kept separate from Aggregation rather than replacing it: every widget
    /// saved before this existed has an Aggregation and no formula, and they
    /// must keep rendering exactly as they do now. An empty value here means
    /// "use Aggregation", which is what WidgetFormula.FromJson falls back to.
    /// </summary>
    [MaxLength(600)]
    public string FormulaJson { get; set; } = "";

    [MaxLength(200)]
    public string FilterField { get; set; } = "";

    [MaxLength(20)]
    public string FilterOperator { get; set; } = "contains";

    [MaxLength(500)]
    public string FilterValue { get; set; } = "";

    public int TopN { get; set; } = 0;

    public bool IsShared { get; set; }

    [MaxLength(100)]
    public string OwnerUserName { get; set; } = "";

    public int Width { get; set; } = 2;

    public int DisplayOrder { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>
    /// The dataset keys of a widget, in order, de-duplicated. Defined here so
    /// the builder, the catalog read and the render path cannot disagree
    /// about what "this visual's data" means.
    /// </summary>
    public static List<string> ParseDatasetKeys(string? csv, string? fallback)
    {
        var values = (csv ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (values.Count == 0 && !string.IsNullOrWhiteSpace(fallback))
            values.Add(fallback.Trim());

        return values;
    }

    /// <summary>Convenience for call sites that have the entity to hand.</summary>
    public List<string> DatasetKeys() => ParseDatasetKeys(DatasetKeysCsv, DatasetKey);
}
