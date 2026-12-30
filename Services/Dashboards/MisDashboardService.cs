using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Dashboard;
using MIS.KPI.Models.KPI;

namespace MIS.KPI.Services.Dashboards;

/// <summary>
/// Builds dashboard view models directly from the imported MIS_* worksheets
/// (MIS_Monthly, MIS_Project, MIS_Kaizen, MIS_Highlight, MIS_scoreCard,
/// MIS_Security, MIS_SecurityThreat, MIS_SumKaizen). Shows imported data only.
/// </summary>
public sealed class MisDashboardService
{
    private readonly AppDbContext _db;
    private readonly DataCatalogService _catalog;
    private readonly LiveKpiScoringService _liveScoring;

    public MisDashboardService(AppDbContext db, DataCatalogService catalog, LiveKpiScoringService liveScoring)
    {
        _db = db;
        _catalog = catalog;
        _liveScoring = liveScoring;
    }

    public async Task<MainDashboardViewModel> GetMainDashboardAsync(string fiscalYear)
    {
        var model = new MainDashboardViewModel
        {
            FiscalYear = fiscalYear
        };

        model.AvailableFiscalYears = (await _db.MisMonthly
                .AsNoTracking()
                .Select(x => x.FY)
                .Distinct()
                .ToListAsync())
            .Where(fy => !string.IsNullOrWhiteSpace(fy))
            .OrderByDescending(fy => fy)
            .ToList();

        var monthly = await _db.MisMonthly
            .AsNoTracking()
            .Where(x => x.FY.Replace("/", "") == fiscalYear.Replace("/", ""))
            .ToListAsync();

        model.TotalKpiItems = monthly.Count;
        model.OverallAchievementPct = AveragePct(monthly.Select(x => x.Achieve));

        // Department target from the imported MisTargets table. A fiscal-year
        // specific row wins over the general overall target, matching how
        // dim_kpi_target is laid out. Stored as a fraction (0.97) and
        // converted to a percentage for display.
        var targets = await _db.MisTargets.AsNoTracking().ToListAsync();
        var fyNorm = fiscalYear.Replace("/", "");
        var chosen = targets.FirstOrDefault(t =>
                         t.FY.Replace("/", "") == fyNorm && (t.TargetValue ?? t.Target).HasValue)
                     ?? targets.FirstOrDefault(t =>
                         string.IsNullOrWhiteSpace(t.FY) && (t.TargetValue ?? t.Target).HasValue);
        var raw = chosen?.TargetValue ?? chosen?.Target;
        model.DepartmentTargetPct = raw.HasValue
            ? (raw.Value <= 1.0 ? raw.Value * 100.0 : raw.Value)
            : null;

        model.GroupPerformance = monthly
            .Where(x => !string.IsNullOrWhiteSpace(x.Group))
            .GroupBy(x => x.Group.Trim())
            .Select(g => new GroupPerformanceItem
            {
                Group = g.Key,
                ItemCount = g.Count(),
                AveragePct = AveragePct(g.Select(x => x.Achieve))
            })
            .OrderByDescending(x => x.ItemCount)
            .ToList();

        model.MonthlyTrend = monthly
            .Select(x => new { Date = TryParseDate(x.Date), x.Achieve })
            .Where(x => x.Date.HasValue)
            .GroupBy(x => new DateTime(x.Date!.Value.Year, x.Date.Value.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => new MonthlyTrendPoint
            {
                Label = g.Key.ToString("MMM yyyy", CultureInfo.InvariantCulture),
                AveragePct = AveragePct(g.Select(x => x.Achieve))
            })
            .ToList();

        // Projects, kaizen and threats are all scoped to the selected fiscal
        // year.
        var projects = await _db.MisProjects
            .AsNoTracking()
            .Where(x => x.FY.Replace("/", "") == fiscalYear.Replace("/", ""))
            .ToListAsync();
        model.TotalProjects = projects.Count;
        model.CompletedProjects = projects.Count(x =>
            StatusWords.IsComplete(x.Status));
        model.WIPProjects = projects.Count(x =>
            StatusWords.IsInProgress(x.Status));

        model.ProjectStatusBreakdown = projects
            .Where(x => !string.IsNullOrWhiteSpace(x.Status))
            .GroupBy(x => x.Status.Trim())
            .Select(g => new StatusCountItem { Status = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToList();

        // Filtered in SQL. This used to load every Kaizen row for every fiscal
        // year and then throw most of them away in memory, which is the single
        // most expensive thing the dashboard did on a table that has grown.
        var normalisedFiscalYear = fiscalYear.Replace("/", "");
        var kaizens = await _db.MisKaizens
            .AsNoTracking()
            .Where(x => x.FY.Replace("/", "") == normalisedFiscalYear)
            .ToListAsync();
        model.TotalKaizen = kaizens.Count;
        model.KaizenThisFy = kaizens.Count;
        model.RecentKaizens = kaizens
            .OrderByDescending(x => x.No)
            .Take(6)
            .ToList();

        var threatsThisFy = await _db.MisSecurityThreats
            .AsNoTracking()
            .Where(x => x.FY.Replace("/", "") == fiscalYear.Replace("/", ""))
            .ToListAsync();

        model.TotalSecurityThreatsThisFy = threatsThisFy.Count;
        model.SecurityThreatPointsThisFy = threatsThisFy.Sum(x => x.Point ?? 0);
        model.TopThreats = threatsThisFy
            .Where(x => !string.IsNullOrWhiteSpace(x.Threat))
            .GroupBy(x => x.Threat.Trim())
            .Select(g => new ThreatCategoryItem
            {
                Threat = g.Key,
                Points = g.Sum(x => x.Point ?? 0)
            })
            .OrderByDescending(x => x.Points)
            .Take(6)
            .ToList();

        var scoreCards = await _db.MisScoreCards.AsNoTracking().ToListAsync();
        var latestScoreCard = scoreCards
            .Select(x => new { Entity = x, Date = TryParseDate(x.Date) })
            .OrderByDescending(x => x.Date ?? DateTime.MinValue)
            .ThenByDescending(x => x.Entity.No)
            .FirstOrDefault();

        if (latestScoreCard is not null)
        {
            model.LatestScorecardFy = latestScoreCard.Entity.FY;
            model.LatestScorecardIndicator = latestScoreCard.Entity.ScorecardIndicator;
            model.LatestScorecardFinding = latestScoreCard.Entity.Finding;
            model.LatestScorecardNote = latestScoreCard.Entity.Note;
        }

        var sumKaizen = await _db.MisSumKaizens.AsNoTracking().OrderBy(x => x.FY).ToListAsync();
        model.KaizenSummary = sumKaizen
            .Select(x => new KaizenSummaryItem
            {
                FY = x.FY,
                Status = x.Status,
                Plan = x.Plan,
                Actual = x.Actual,
                Percentage = x.Percentage
            })
            .ToList();

        var highlightsThisFy = await _db.MisHighlights
            .AsNoTracking()
            .Where(x => x.FY.Replace("/", "") == fiscalYear.Replace("/", ""))
            .OrderByDescending(x => x.No)
            .Take(6)
            .ToListAsync();

        model.RecentHighlights = highlightsThisFy;

        if (model.RecentHighlights.Count == 0)
        {
            model.RecentHighlights = await _db.MisHighlights
                .AsNoTracking()
                .OrderByDescending(x => x.No)
                .Take(6)
                .ToListAsync();
        }

        await PopulateKpiCatalogAsync(model, fiscalYear);
        await PopulateHelpdeskAsync(model);

        // The Excel_ tables are the lossless workbook snapshot. Keep the
        // dashboard inventory tied to those tables so the count represents
        // actual Excel worksheets, not the additional typed compatibility
        // tables used by the KPI calculations.
        var workbookDatasets = (await _catalog.ListAsync())
            .Where(x => x.Key.StartsWith("Excel_", StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        model.WorkbookDatasets = workbookDatasets;
        model.WorkbookDatasetCount = workbookDatasets.Count;
        model.WorkbookRowCount = workbookDatasets.Sum(x => x.RowCount);

        return model;
    }

    /// <summary>
    /// Picks the fiscal year the Main dashboard should default to: the
    /// preferred year if it has monthly data, otherwise the most recent
    /// fiscal year that actually has data ("FYxxxx" sorts correctly as text).
    /// </summary>
    public async Task<string> ResolveFiscalYearAsync(string preferredFiscalYear) 
    {
        var latest = await _db.MisMonthly
            .AsNoTracking()
            .Select(x => x.FY)
            .Distinct()
            .ToListAsync();

        // "FY26/27" and "FY2627" are the same year. The spelling in the data is
        // returned so the fiscal-year list on the page can select it.
        var wanted = preferredFiscalYear.Replace("/", "");
        var match = latest.FirstOrDefault(fy => (fy ?? "").Replace("/", "") == wanted);
        if (match is not null)
            return match;

        return latest
            .Where(fy => !string.IsNullOrWhiteSpace(fy))
            .OrderByDescending(fy => fy)
            .FirstOrDefault() ?? preferredFiscalYear;
    }

    /// <summary>
    /// Returns the dim_kpi_master + fact_kpi_score_snapshot rows for the given
    /// KPI ids only, joined the same way PopulateKpiCatalogAsync joins the
    /// full 12-KPI catalog for the Main dashboard. Used by the five secondary
    /// dashboard pages (ItPerformance, ItProject, Cybersecurity, Sustainable,
    /// Safety) to show only the KPIs each page owns, as follows:
    ///   Cybersecurity  -> KPI 1  (Cyber Risk Incident)
    ///   ItPerformance  -> KPI 2  (Critical IT Service Availability)
    ///   ItProject      -> KPI 5  (Roadmap on-time delivery)
    ///   Safety         -> KPI 7  (Safety Accident), 8 (Hiyari-Hatto Submission)
    ///   Sustainable    -> KPI 3  (Resilience & Recoverability), 4 (Helpdesk/Change Success),
    ///                     6 (Non-Conformance Report), 9 (ChatGPT Utilization),
    ///                     10 (Kaizen Submission & Execution), 11 (Training Hours),
    ///                     12 (Controllable OPEX Reduction)
    /// Returns an empty list (not an error) when dim_kpi_master has not been
    /// imported yet, so pages still render.
    /// </summary>
    public async Task<List<KpiCatalogItem>> GetKpiCatalogAsync(string fiscalYear, params int[] kpiIds)
    {
        if (kpiIds.Length == 0)
            return new List<KpiCatalogItem>();

        var kpis = await _db.KpiMaster
            .AsNoTracking()
            .Where(x => kpiIds.Contains(x.KpiId))
            .ToListAsync();
        kpis = ForYear(kpis, fiscalYear);

        if (kpis.Count == 0)
            return new List<KpiCatalogItem>();

        var snapshots = await _db.KpiScoreSnapshots
            .AsNoTracking()
            .Where(x => kpiIds.Contains(x.KpiId))
            .ToListAsync();

        var latestByKpi = snapshots
            .GroupBy(x => x.KpiId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());

        // Only this page's KPIs are computed - passing the ids through avoids
        // scoring all twelve on a page that displays one or two.
        var allLive = await _liveScoring.ComputeAllAsync(fiscalYear, kpiIds);
        var live = allLive.ToDictionary(x => x.KpiId);

        return kpis
            .OrderBy(x => x.KpiId)
            .Select(x => BuildKpiCatalogItem(x, latestByKpi, live))
            .ToList();
    }

    /// <summary>
    /// One row per KPI: the selected year's framework, or the newest one when
    /// that year has none. Two years in one workbook would otherwise list
    /// every KPI twice.
    /// </summary>
    public static List<KpiMasterEntity> ForYear(List<KpiMasterEntity> kpis, string fiscalYear)
    {
        var wanted = fiscalYear.Replace("/", "");
        return kpis
            .GroupBy(x => x.KpiId)
            .Select(g => g.OrderByDescending(x => x.FiscalYear.Replace("/", "") == wanted)
                .ThenByDescending(x => x.FiscalYear)
                .ThenByDescending(x => x.Id)
                .First())
            .ToList();
    }

    private async Task PopulateKpiCatalogAsync(MainDashboardViewModel model, string fiscalYear)
    {
        var kpis = ForYear(await _db.KpiMaster.AsNoTracking().ToListAsync(), fiscalYear);
        if (kpis.Count == 0)
            return;

        var snapshots = await _db.KpiScoreSnapshots.AsNoTracking().ToListAsync();
        var latestByKpi = snapshots
            .GroupBy(x => x.KpiId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());

        var live = (await _liveScoring.ComputeAllAsync(fiscalYear)).ToDictionary(x => x.KpiId);

        model.TotalWeightagePct = Math.Round(kpis.Sum(x => x.WeightagePct ?? 0) * 100, 1);

        model.KpiCatalog = kpis
            .OrderByDescending(x => x.WeightagePct ?? 0)
            .Select(x => BuildKpiCatalogItem(x, latestByKpi, live))
            .ToList();
    }

    /// <summary>
    /// Merges a KPI's live computation (when one exists and produced a Mark)
    /// with its last known fact_kpi_score_snapshot value. Live always wins
    /// when it has a real Mark; the snapshot is the fallback, never the
    /// other way around, so a page never shows a stale number when fresh
    /// data is available to compute from.
    /// </summary>
    private static KpiCatalogItem BuildKpiCatalogItem(
        KpiMasterEntity x,
        Dictionary<int, KpiScoreSnapshotEntity> latestByKpi,
        Dictionary<int, KpiLiveScoreResult> live)
    {
        var hasSnapshot = latestByKpi.TryGetValue(x.KpiId, out var snap);
        var hasLive = live.TryGetValue(x.KpiId, out var liveResult);
        var liveHasMark = hasLive && liveResult!.Mark.HasValue;

        var weightagePct = x.WeightagePct;

        // Marks come ONLY from a live computation over the data currently in
        // the database. The stored fact_kpi_score_snapshot value is never
        // substituted when live data is missing: doing so meant a KPI kept
        // displaying a score from a previous import after its data had been
        // cleared, which is exactly the stale-figure problem this avoids.
        // No data for this fiscal year means no mark - the page says so.
        double? mark = liveHasMark ? liveResult!.Mark : null;
        double? totalScore = mark.HasValue ? mark.Value * (weightagePct ?? 0) : null;

        string basis;
        if (hasLive)
        {
            // Covers all three live outcomes: a real mark, a genuinely
            // pending one (KPI 5 before its milestone), and "no data yet",
            // each of which carries its own explanation.
            basis = liveResult!.Basis;
        }
        else if (hasSnapshot && snap!.Mark.HasValue)
        {
            basis = "No live calculation available for this KPI. Last recorded snapshot: "
                    + snap.Mark.Value.ToString("0.#") + " (" + snap.SnapshotLabel + "), shown for reference only.";
        }
        else
        {
            basis = "Not yet scored - no data has been imported for this KPI.";
        }

        return new KpiCatalogItem
        {
            KpiId = x.KpiId,
            KpiName = x.KpiName,
            FocusArea = x.FocusArea,
            Target = x.Target,
            WeightagePct = weightagePct,
            CriticalityPriority = x.CriticalityPriority,
            CriticalityGroup = x.CriticalityGroup,
            LatestMark = mark,
            LatestTotalScore = totalScore,
            // Gated on hasLive, not liveHasMark: a couple of KPIs (e.g. KPI 3
            // with too few DR drills to score) compute a real ActualDisplay
            // figure without being able to assign a Mark yet. That figure is
            // still worth showing even though there's no mark for it.
            ActualDisplay = hasLive ? liveResult!.ActualDisplay : "",
            IsLive = liveHasMark,
            Basis = basis,
        };
    }

    private async Task PopulateHelpdeskAsync(MainDashboardViewModel model)
    {
        // Every column on this table is NVARCHAR(MAX), including Message and
        // Subject. The summary below needs five of them, so only those are
        // fetched - pulling whole ticket bodies back just to count statuses is
        // what made opening the dashboard feel like the app had stalled.
        var tickets = await _db.HelpdeskTickets
            .AsNoTracking()
            .Select(x => new
            {
                x.Status,
                x.Category,
                x.Priority,
                x.CreatedDate,
                x.ResolvedDate
            })
            .ToListAsync();
        if (tickets.Count == 0)
            return;

        var summary = new HelpdeskSummary
        {
            TotalTickets = tickets.Count,
            ResolvedTickets = tickets.Count(x =>
                x.Status.Trim().Equals("Resolved", StringComparison.OrdinalIgnoreCase) ||
                x.Status.Trim().Equals("Closed", StringComparison.OrdinalIgnoreCase))
        };
        summary.OpenTickets = summary.TotalTickets - summary.ResolvedTickets;

        var resolutionDays = tickets
            .Select(x => new { Created = TryParseDate(x.CreatedDate), Resolved = TryParseDate(x.ResolvedDate) })
            .Where(x => x.Created.HasValue && x.Resolved.HasValue && x.Resolved >= x.Created)
            .Select(x => (x.Resolved!.Value - x.Created!.Value).TotalDays)
            .ToList();

        summary.AverageResolutionDays = resolutionDays.Count == 0
            ? null
            : Math.Round(resolutionDays.Average(), 1);

        summary.ByStatus = tickets
            .Where(x => !string.IsNullOrWhiteSpace(x.Status))
            .GroupBy(x => x.Status.Trim())
            .Select(g => new StatusCountItem { Status = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToList();

        summary.ByCategory = tickets
            .Where(x => !string.IsNullOrWhiteSpace(x.Category))
            .GroupBy(x => x.Category.Trim())
            .Select(g => new StatusCountItem { Status = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(8)
            .ToList();

        summary.ByPriority = tickets
            .Where(x => !string.IsNullOrWhiteSpace(x.Priority))
            .GroupBy(x => x.Priority.Trim())
            .Select(g => new StatusCountItem { Status = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToList();

        model.Helpdesk = summary;
    }


    private static double AveragePct(IEnumerable<double?> values)
    {
        var list = values.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        return list.Count == 0 ? 0 : Math.Round(list.Average() * 100, 1);
    }

    private static DateTime? TryParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
            return value;

        string[] formats =
        {
            "M/d/yyyy", "d/M/yyyy", "yyyy-MM-dd", "MM/dd/yyyy", "dd-MM-yyyy"
        };

        return DateTime.TryParseExact(raw, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact)
            ? exact
            : null;
    }
}
