using MIS.KPI.Models.Data;
using MIS.KPI.Models.MIS;
using MIS.KPI.Models.Reports;

namespace MIS.KPI.Models.Dashboard;

public sealed class MainDashboardViewModel
{
    public string FiscalYear { get; set; } = "FY2627";
    public List<string> AvailableFiscalYears { get; set; } = new();

    // Headline KPI cards - built from MIS_Monthly, MIS_Project, MIS_Kaizen and MIS_SecurityThreat.
    public int TotalKpiItems { get; set; }
    public double OverallAchievementPct { get; set; }

    /// <summary>
    /// Department target as a percentage, read from MisTargets (dim_kpi_target).
    /// Null when no target has been imported.
    /// </summary>
    public double? DepartmentTargetPct { get; set; }
    public int TotalProjects { get; set; }
    public int CompletedProjects { get; set; }
    public int WIPProjects { get; set; }
    public int TotalKaizen { get; set; }
    public int KaizenThisFy { get; set; }
    public int TotalSecurityThreatsThisFy { get; set; }
    public double SecurityThreatPointsThisFy { get; set; }

    // Latest scorecard - MIS_scoreCard does not always have a row for the active FY,
    // so this reflects whichever FY has the most recent entry.
    public string LatestScorecardFy { get; set; } = "-";
    public double? LatestScorecardIndicator { get; set; }
    public double? LatestScorecardFinding { get; set; }
    public string LatestScorecardNote { get; set; } = "";

    // Kaizen program summary - MIS_SumKaizen.
    public List<KaizenSummaryItem> KaizenSummary { get; set; } = new();

    // Charts.
    public List<GroupPerformanceItem> GroupPerformance { get; set; } = new();
    public List<MonthlyTrendPoint> MonthlyTrend { get; set; } = new();
    public List<StatusCountItem> ProjectStatusBreakdown { get; set; } = new();
    public List<ThreatCategoryItem> TopThreats { get; set; } = new();

    // Recent activity tables.
    public List<MisHighlightEntity> RecentHighlights { get; set; } = new();
    public List<MisKaizenEntity> RecentKaizens { get; set; } = new();

    // KPI Master catalog (dim_kpi_master + fact_kpi_score_snapshot) - the
    // weighted KPI list behind the dashboard.
    public List<KpiCatalogItem> KpiCatalog { get; set; } = new();
    public double TotalWeightagePct { get; set; }

    // Helpdesk ticket snapshot (fact_helpdesk_ticket).
    public HelpdeskSummary Helpdesk { get; set; } = new();

    public List<DashboardWidgetDataViewModel> CustomWidgets { get; set; } = new();

    // Complete imported workbook inventory. Includes typed and dynamic sheets.
    public List<DatasetInfo> WorkbookDatasets { get; set; } = new();
    public int WorkbookDatasetCount { get; set; }
    public int WorkbookRowCount { get; set; }
}

public sealed class KpiCatalogItem
{
    public int KpiId { get; set; }
    public string KpiName { get; set; } = "";
    public string FocusArea { get; set; } = "";
    public string Target { get; set; } = "";
    public double? WeightagePct { get; set; }
    public string CriticalityPriority { get; set; } = "";
    public string CriticalityGroup { get; set; } = "";
    public double? LatestMark { get; set; }
    public double? LatestTotalScore { get; set; }

    /// <summary>
    /// The actual computed figure behind LatestMark (e.g. "95.0% average
    /// uptime") - this was being computed by LiveKpiScoringService all
    /// along but dropped before it reached the page, so cards only ever
    /// showed the 1-5 mark, never the real number driving it. Empty when
    /// there's no live computation to show one for.
    /// </summary>
    public string ActualDisplay { get; set; } = "";

    /// <summary>
    /// True when LatestMark was computed just now from real operational data
    /// (see LiveKpiScoringService) rather than read from the frozen
    /// fact_kpi_score_snapshot value.
    /// </summary>
    public bool IsLive { get; set; }

    /// <summary>
    /// Human-readable explanation of what LatestMark is based on - either
    /// the live computation's data source, or a note that no live data
    /// exists yet and this is the last known snapshot.
    /// </summary>
    public string Basis { get; set; } = "";
}

public sealed class HelpdeskSummary
{
    public int TotalTickets { get; set; }
    public int OpenTickets { get; set; }
    public int ResolvedTickets { get; set; }
    public double? AverageResolutionDays { get; set; }
    public List<StatusCountItem> ByStatus { get; set; } = new();
    public List<StatusCountItem> ByCategory { get; set; } = new();
    public List<StatusCountItem> ByPriority { get; set; } = new();
}

public sealed class GroupPerformanceItem
{
    public string Group { get; set; } = "";
    public double AveragePct { get; set; }
    public int ItemCount { get; set; }
}

public sealed class MonthlyTrendPoint
{
    public string Label { get; set; } = "";
    public double AveragePct { get; set; }
}

public sealed class StatusCountItem
{
    public string Status { get; set; } = "";
    public int Count { get; set; }
}

public sealed class ThreatCategoryItem
{
    public string Threat { get; set; } = "";
    public double Points { get; set; }
}

public sealed class KaizenSummaryItem
{
    public string FY { get; set; } = "";
    public string Status { get; set; } = "";
    public double? Plan { get; set; }
    public double? Actual { get; set; }
    public double? Percentage { get; set; }
}


public sealed class CategoryPerformanceItem
{
    public string Group { get; set; } = "";
    public string Category { get; set; } = "";
    public double? TargetPct { get; set; }
    public double AveragePct { get; set; }
    public int ItemCount { get; set; }
}

public sealed class ItProjectViewModel
{
    public int TotalProjects { get; set; }
    public int CompletedProjects { get; set; }
    public int WIPProjects { get; set; }
    public int TbpProjects { get; set; }
    public int KaizenLinkedProjects { get; set; }

    public List<StatusCountItem> StatusBreakdown { get; set; } = new();
    public List<GroupPerformanceItem> ProjectsByGroup { get; set; } = new();
    public List<MisProjectEntity> Projects { get; set; } = new();

    public int SystemEnhancementKaizenCount { get; set; }
    public List<MisKaizenEntity> SystemEnhancementKaizens { get; set; } = new();

    public List<DashboardWidgetDataViewModel> CustomWidgets { get; set; } = new();
}

public sealed class CybersecurityViewModel
{
    public int Incidents { get; set; }
    public int MajorIncidents { get; set; }
    public List<MisSecurityEntity> Controls { get; set; } = new();
}

public sealed class SustainableViewModel
{
    public double Kaizen { get; set; }
    public double Opex { get; set; }
    public List<MisOpexEntity> OpexRows { get; set; } = new();
}

public sealed class DataTableViewModel
{
    public List<DatasetInfo> Tables { get; set; } = new();
    public string SelectedKey { get; set; } = "";
    public string SelectedLabel { get; set; } = "";
    public List<string> Headers { get; set; } = new();
    public List<Dictionary<string, string>> Rows { get; set; } = new();
}

public sealed class ImportViewModel
{
    public List<DynamicTableCatalogEntity> CustomTables { get; set; } = new();
    public bool SharePointConfigured { get; set; }
    public int AutoSyncMinutes { get; set; }
    public DateTime? NextAutoSyncUtc { get; set; }
    public DateTime? LastSyncUtc { get; set; }
    public string LastSyncMessage { get; set; } = "";
    public bool LastSyncFailed { get; set; }
    public string? Message { get; set; }
    public bool IsError { get; set; }
}

/// <summary>Result of the Navigator-style pre-import preview (see ImportController.PreviewFile).</summary>
public sealed class ImportPreviewResult
{
    public string FileName { get; set; } = "";
    public List<ImportPreviewSheet> Sheets { get; set; } = new();
    public string? Error { get; set; }
}

public sealed class ImportPreviewSheet
{
    public string Name { get; set; } = "";
    public int RowCount { get; set; }
    public int ColumnCount { get; set; }
    public bool Truncated { get; set; }
    public bool Recognized { get; set; }
    public List<string> Columns { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();

    /// <summary>
    /// The underlying SQL table name for this sheet. Only populated when the
    /// preview is built from already-imported data (see
    /// ImportController.PreviewExistingData) - used to identify which
    /// dataset(s) to remove when deleting.
    /// </summary>
    public string? TableName { get; set; }
}

public sealed class ChartBuilderViewModel
{
    public string PageKey { get; set; } = "Dashboard";
    public List<DatasetInfo> Datasets { get; set; } = new();
    public List<SavedChartEntity> SavedCharts { get; set; } = new();
}

public sealed class PaginationViewModel
{
    public int CurrentPage { get; set; } = 1;
    public int PageSize { get; set; } = 15;
    public int TotalItems { get; set; }
    public int TotalPages =>
        Math.Max(1, (int)Math.Ceiling(TotalItems / (double)PageSize));
    /// <summary>Razor Page the paging links point to, e.g. "/Log/Index".</summary>
    public string Page { get; set; } = "";
    public Dictionary<string, string?> RouteValues { get; set; } = new();
    public int[] PageSizeOptions { get; set; } = new[] { 15, 20, 50, 100 };
}
