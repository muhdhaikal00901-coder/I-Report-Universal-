using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.KPI;
using MIS.KPI.Models.MIS;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.KpiData;

/// <summary>URL: /KpiData. Handler: Save (POST form) at /KpiData/Save.</summary>
public sealed class IndexModel : BasePageModel
{
    private readonly AppDbContext _db;
    private readonly ScoringService _scoring;
    private readonly WeightedKpiService _weighted;

    public IndexModel(
        AppDbContext db,
        ScoringService scoring,
        WeightedKpiService weighted,
        IConfiguration configuration)
    {
        MilestonePlan = RoadmapMilestone.From(configuration);
        _db = db;
        _scoring = scoring;
        _weighted = weighted;
    }

    /// <summary>Everything the page shows.</summary>
    public List<MisKpiWeightEntity> Data { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync(int? edit, string month = "Apr", int pageNumber = 1, int pageSize = 15)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        pageSize = NormalizePageSize(pageSize);
        var page = Math.Max(1, pageNumber);

        // The editable rows are derived from the IMPORTED KPI framework
        // (dim_kpi_master), never from a hardcoded list. If a KPI from the imported master has no
        // editable row for this month yet, one is created on the fly using
        // that KPI's real name and weightage - so the page always mirrors
        // whatever was actually imported.
        await SyncEditableRowsFromImportedMasterAsync(month);

        var query = _db.MisKpiWeights
            .Where(x => x.FY == CurrentFiscalYear && x.Month == month)
            .OrderBy(x => x.KpiName);

        var totalItems = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)pageSize));
        page = Math.Min(page, totalPages);

        var rows = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        ViewData["EditRow"] = edit.HasValue
            ? await _db.MisKpiWeights.FirstOrDefaultAsync(x => x.Id == edit.Value)
            : null;
        ViewData["Month"] = month;
        ViewData["Pagination"] = new PaginationViewModel
        {
            CurrentPage = page,
            PageSize = pageSize,
            TotalItems = totalItems,
            Page = "/KpiData/Index",
            RouteValues = new Dictionary<string, string?>
            {
                ["month"] = month,
                ["edit"] = edit?.ToString(),
                ["pageSize"] = pageSize.ToString()
            }
        };

        Milestone = await LatestMilestoneAsync();
        Data = rows;
        return Page();
    }

    /// <summary>POST /KpiData/Save</summary>
    public async Task<IActionResult> OnPostSaveAsync(
        int id,
        double? rawResult,
        bool hasMajorIncident,
        bool recoveredLate,
        string evidence,
        string month = "Apr")
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!CanManageData)
            return AdminRequired();

        try
        {
            var row = await _db.MisKpiWeights.FindAsync(id)
                ?? throw new InvalidOperationException("KPI row was not found.");

            row.RawResult = rawResult;
            row.HasMajorIncident = hasMajorIncident;
            row.RecoveredLate = recoveredLate;
            row.Evidence = evidence ?? "";

            if (rawResult is null)
                throw new InvalidOperationException("Enter the raw result before saving.");

            var master = MisDashboardService
                .ForYear(await _db.KpiMaster.AsNoTracking().ToListAsync(), CurrentFiscalYear)
                .FirstOrDefault(x => x.KpiName == row.KpiName);
            var score = ScoreFor(row.KpiName, rawResult.Value, master);

            if (row.HasMajorIncident)
                score = Math.Min(score, 2);

            if (row.RecoveredLate)
                score = Math.Min(score, 3);

            row.Score = score;
            await _weighted.SaveScoreAsync(row, _scoring);

            TempData["Success"] = "KPI score saved successfully.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToPage("/KpiData/Index", new { month });
    }

    private const string CurrentFiscalYear = "FY26/27";

    // Counts where the target is zero.
    private static bool IsZeroTarget(string kpiName) =>
        kpiName.Contains("Incident", StringComparison.OrdinalIgnoreCase) ||
        kpiName.Contains("Finding", StringComparison.OrdinalIgnoreCase) ||
        kpiName.Contains("Accident", StringComparison.OrdinalIgnoreCase);

    private static bool IsSaving(string kpiName) =>
        kpiName.Contains("OPEX", StringComparison.OrdinalIgnoreCase);

    /// <summary>What to type in the raw result box, shown beside it.</summary>
    public static string InputHint(string kpiName) =>
        IsZeroTarget(kpiName) ? "Number of cases this month. The target is 0."
        : IsSaving(kpiName) ? "Saving against budget, in percent. Use a minus sign if overspent."
        : "The result in the same unit as the KPI's target, for example 98 for 98%.";

    /// <summary>
    /// The 1-5 mark. Zero-target counts and savings use the same bands as
    /// LiveKpiScoringService; everything else is judged against its target.
    /// </summary>
    private int ScoreFor(string kpiName, double raw, KpiMasterEntity? master)
    {
        if (IsZeroTarget(kpiName))
        {
            if (raw <= 0) return 5;
            return raw <= 1 && !kpiName.Contains("Accident", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        }

        if (IsSaving(kpiName))
            return raw < 0 ? 1 : raw < 5 ? 2 : raw < 7 ? 3 : raw < 10 ? 4 : 5;

        return _scoring.ComputeBaseScore(raw, TargetOf(master));
    }

    /// <summary>
    /// The number in the KPI's own target text ("97% uptime", "12 kaizen per
    /// year"). Only a number with a unit counts, so a date is not a target.
    /// </summary>
    private static double TargetOf(KpiMasterEntity? master)
    {
        foreach (var text in new[] { master?.TargetDetailed, master?.Target })
        {
            var match = System.Text.RegularExpressions.Regex.Match(
                text ?? "", @"(\d+(?:\.\d+)?)\s*(?:%|hours?\b|kaizen\b|per\b)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (match.Success)
                return double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        return 100;
    }

    /// <summary>POST /KpiData/SaveMilestone - the roadmap milestone KPI 5 is scored on.</summary>
    public async Task<IActionResult> OnPostSaveMilestoneAsync(
        string? status, DateTime? decisionDate, string? approver)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!CanManageData)
            return AdminRequired();

        status = MilestoneStatuses.FirstOrDefault(x => x.Equals(status, StringComparison.OrdinalIgnoreCase))
                 ?? MilestoneStatuses[0];

        if (StatusWords.IsComplete(status) && decisionDate is null)
        {
            TempData["Error"] = "Enter the date the milestone was completed.";
            return RedirectToPage("/KpiData/Index");
        }

        var gate = await LatestMilestoneAsync();
        if (gate is null)
        {
            gate = new MisStageGateEntity { FY = CurrentFiscalYear, Gate = MilestonePlan.Name };
            _db.MisStageGates.Add(gate);
        }

        gate.Status = status;
        gate.DecisionDate = decisionDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "";
        gate.Approver = approver?.Trim() ?? "";
        await _db.SaveChangesAsync();

        TempData["Success"] = "Milestone saved.";
        return RedirectToPage("/KpiData/Index");
    }

    public static readonly string[] MilestoneStatuses = { "Not Started", "In Progress", "Completed" };

    /// <summary>Its name and due date, from configuration.</summary>
    public RoadmapMilestone MilestonePlan { get; }

    /// <summary>The milestone shown in the form.</summary>
    public MisStageGateEntity? Milestone { get; private set; }

    private Task<MisStageGateEntity?> LatestMilestoneAsync() =>
        _db.MisStageGates
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();

    private static int NormalizePageSize(int pageSize) =>
        pageSize is 15 or 20 ? pageSize : 15;

    /// <summary>
    /// Mirrors the imported dim_kpi_master into the editable MisKpiWeights
    /// rows for the given month: adds rows for imported KPIs that have none,
    /// keeps weightages in step with the master, and removes rows whose KPI
    /// is no longer in the imported data (so clearing or re-importing leaves
    /// nothing behind). Does nothing at all when no KPI master has been
    /// imported - the page then correctly shows an empty list.
    /// </summary>
    private async Task SyncEditableRowsFromImportedMasterAsync(string month)
    {
        var master = MisDashboardService
            .ForYear(await _db.KpiMaster.AsNoTracking().ToListAsync(), CurrentFiscalYear)
            .GroupBy(x => x.KpiName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        var existing = await _db.MisKpiWeights
            .Where(x => x.FY == CurrentFiscalYear && x.Month == month)
            .ToListAsync();

        if (master.Count == 0)
        {
            // No imported framework - there is nothing legitimate to show.
            if (existing.Count > 0)
            {
                _db.MisKpiWeights.RemoveRange(existing);
                await _db.SaveChangesAsync();
            }
            return;
        }

        var masterNames = master
            .Select(m => m.KpiName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var changed = false;

        // Drop editable rows for KPIs that are not in the imported master.
        var orphans = existing.Where(x => !masterNames.Contains(x.KpiName)).ToList();
        if (orphans.Count > 0)
        {
            _db.MisKpiWeights.RemoveRange(orphans);
            existing = existing.Except(orphans).ToList();
            changed = true;
        }

        var byName = existing.ToDictionary(x => x.KpiName, StringComparer.OrdinalIgnoreCase);

        foreach (var m in master)
        {
            if (string.IsNullOrWhiteSpace(m.KpiName)) continue;
            var weight = m.WeightagePct ?? 0;

            if (byName.TryGetValue(m.KpiName, out var row))
            {
                // Keep the weight aligned with the imported master; leave the
                // admin's own raw value and evidence untouched.
                if (Math.Abs(row.Weight - weight) > 0.0001)
                {
                    row.Weight = weight;
                    changed = true;
                }
            }
            else
            {
                _db.MisKpiWeights.Add(new MisKpiWeightEntity
                {
                    FY = CurrentFiscalYear,
                    Month = month,
                    KpiName = m.KpiName,
                    Weight = weight
                });
                changed = true;
            }
        }

        if (changed)
            await _db.SaveChangesAsync();
    }
}
