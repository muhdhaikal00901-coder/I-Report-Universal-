namespace MIS.KPI.Models.Dashboard;


public sealed class WorkbookDataPageViewModel
{
    public string FiscalYear { get; set; } = "FY2627";
    public string PageKey { get; set; } = "";
    public string PageDescription { get; set; } = "";
    public int DatasetCount { get; set; }
    public int TotalRows { get; set; }
    public List<WorkbookDataMetric> Metrics { get; set; } = new();
    public List<WorkbookDatasetSection> Datasets { get; set; } = new();
    public List<DashboardWidgetDataViewModel> CustomWidgets { get; set; } = new();

    /// <summary>
    /// Category-specific breakdown charts (bar/doughnut/line) built from the
    /// page's own datasets. One page can show several - e.g. Sustainable now
    /// covers 5+ distinct data sources (OPEX, DR, change management,
    /// governance, digital adoption), so a single chart stopped being enough
    /// once those were added. Empty when there isn't enough data to chart yet.
    /// </summary>
    public List<WorkbookCategoryChartViewModel> Charts { get; set; } = new();

    /// <summary>
    /// The subset of the 12 KPIs (dim_kpi_master /
    /// fact_kpi_score_snapshot) that this page owns - e.g. Cybersecurity owns
    /// Cyber Risk Incident, Resilience &amp; Recoverability and Non-Conformance
    /// Report. Populated by the controller action, not this service, since it
    /// needs AppDbContext (see MisDashboardService.GetKpiCatalogAsync).
    /// </summary>
    public List<KpiCatalogItem> RelatedKpis { get; set; } = new();

    /// <summary>
    /// Tailwind accent color slug used to give each dashboard page its own
    /// identity (e.g. "sky", "violet", "rose", "emerald", "amber").
    /// </summary>
    public string AccentColor { get; set; } = "teal";

    /// <summary>
    /// Records that missed their target this fiscal year, surfaced
    /// separately from the full raw table so the page leads with what
    /// needs attention instead of a wall of every row. Only ItPerformance
    /// populates this today (see WorkbookDataPageService.BuildExceptions);
    /// empty for every other page, and empty here too when nothing missed
    /// target.
    /// </summary>
    public List<WorkbookExceptionRow> Exceptions { get; set; } = new();
}

/// <summary>
/// One record that missed its target, for the "what needs attention" table.
/// Every value is pre-formatted for display (percent strings, formatted
/// dates) since this is presentation data, not raw workbook rows.
/// </summary>
public sealed class WorkbookExceptionRow
{
    public string Date { get; set; } = "";
    public string Category { get; set; } = "";
    public string Target { get; set; } = "";
    public string Achieved { get; set; } = "";
    public string Note { get; set; } = "";
}

/// <summary>
/// A simple chart definition rendered via Chart.js by the
/// _WorkbookCategoryChart partial. Kept intentionally generic so any page
/// can populate it from whichever dataset makes sense for that category.
/// </summary>
public sealed class WorkbookCategoryChartViewModel
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string ChartType { get; set; } = "bar"; // bar | doughnut | line
    public List<string> Labels { get; set; } = new();
    public Dictionary<string, List<double>> Series { get; set; } = new();
}

public sealed class WorkbookDataMetric
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
    public string Detail { get; set; } = "";

    // ------------------------------------------------------------------
    // What the details modal shows for this card. Filled in where the
    // metric is computed (WorkbookDataPageService.BuildMetrics), from the
    // same variables that produced Value, so the working can never drift
    // from the figure on the card.
    // ------------------------------------------------------------------

    /// <summary>The sheet and rows the figure was computed from.</summary>
    public string Dataset { get; set; } = "";

    /// <summary>How the figure is computed, in words.</summary>
    public string Formula { get; set; } = "";

    /// <summary>The arithmetic with this page's actual numbers.</summary>
    public string Working { get; set; } = "";

    /// <summary>What decides the card's colour, when it has one.</summary>
    public string Rule { get; set; } = "";

    /// <summary>
    /// Set by WorkbookDataPageService when it already had the numbers in
    /// hand (an achieved/total pair, a percentage against its target, a
    /// budget against its actual spend). Left as Unknown otherwise, which
    /// is not a failure - see Tone.
    /// </summary>
    public CardStatus Status { get; set; } = CardStatus.Unknown;

    /// <summary>
    /// What the card actually renders. Prefers the explicitly computed
    /// Status, and falls back to reading the card's own caption, figure and
    /// note. That fallback is what lets a metric added to BuildMetrics later
    /// - by anyone, with no status wired up - still colour itself correctly
    /// instead of silently reverting to a decorative tint.
    /// </summary>
    public CardStatus Tone =>
        Status != CardStatus.Unknown
            ? Status
            : CardStatusEvaluator.Infer(Label, Value, Detail);
}

public sealed class WorkbookDatasetSection
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string SheetName { get; set; } = "";
    public string Source { get; set; } = "";
    public int RowCount { get; set; }
    public List<string> Headers { get; set; } = new();
    public List<Dictionary<string, string>> Rows { get; set; } = new();
}
