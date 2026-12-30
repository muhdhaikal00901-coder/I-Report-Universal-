using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Data;
using MIS.KPI.Models.KPI;

namespace MIS.KPI.Services.Kpi;

/// <summary>
/// Computes each of the 12 KPIs from the operational
/// data that actually exists in the database right now, instead of reading a
/// frozen fact_kpi_score_snapshot value.
///
/// Design rule, applied consistently: a KPI is only ever "live" when a real,
/// matching operational record exists for it. When nothing matches, this
/// returns IsLive = false with a plain-English reason - it never invents a
/// number to fill the gap. Callers (see MisDashboardService.GetKpiCatalogAsync)
/// fall back to the last known snapshot Mark in that case.
///
/// Fiscal-year matching is normalised (strips "/") because seed/import data
/// in this codebase is inconsistent about "FY26/27" vs "FY2627" - comparing
/// literally would silently make seeded rows invisible to these queries.
/// </summary>
public sealed class LiveKpiScoringService
{
    private readonly AppDbContext _db;
    private readonly DataCatalogService _catalog;
    private readonly RoadmapMilestone _milestone;

    // The service is registered scoped, so these live for one request. Without
    // them each FindSheetAsync call re-ran DataCatalogService.ListAsync(),
    // which issues roughly twenty COUNT queries plus a dynamic-table listing -
    // about sixty database round trips per page just to locate three sheets.
    private List<DatasetInfo>? _catalogCache;
    private readonly Dictionary<string, DatasetData?> _sheetCache =
        new(StringComparer.OrdinalIgnoreCase);

    public LiveKpiScoringService(AppDbContext db, DataCatalogService catalog, IConfiguration configuration)
    {
        _milestone = RoadmapMilestone.From(configuration);
        _db = db;
        _catalog = catalog;
    }

    /// <summary>
    /// Computes only the KPIs whose ids are passed in, or all twelve when
    /// none are given. Pages that show one or two KPIs previously paid for
    /// all twelve on every request, each hitting the database.
    /// </summary>
    public async Task<List<KpiLiveScoreResult>> ComputeAllAsync(string fiscalYear, params int[] onlyKpiIds)
    {
        var want = onlyKpiIds is { Length: > 0 } ? new HashSet<int>(onlyKpiIds) : null;
        bool Need(int id) => want is null || want.Contains(id);

        var results = new List<KpiLiveScoreResult>();
        if (Need(1)) results.Add(await ComputeKpi1CyberRiskAsync(fiscalYear));
        if (Need(2)) results.Add(await ComputeKpi2UptimeAsync(fiscalYear));
        if (Need(3)) results.Add(await ComputeKpi3DrAsync(fiscalYear));
        if (Need(4)) results.Add(await ComputeKpi4HelpdeskChangeAsync(fiscalYear));
        if (Need(5)) results.Add(await ComputeKpi5RoadmapAsync());
        if (Need(6)) results.Add(await ComputeKpi6NonConformanceAsync(fiscalYear));
        if (Need(7)) results.Add(await ComputeKpi7SafetyAccidentAsync(fiscalYear));
        if (Need(8)) results.Add(await ComputeKpi8HiyariHattoAsync(fiscalYear));
        if (Need(9)) results.Add(await ComputeKpi9ChatGptAsync(fiscalYear));
        if (Need(10)) results.Add(await ComputeKpi10KaizenAsync(fiscalYear));
        if (Need(11)) results.Add(await ComputeKpi11TrainingAsync(fiscalYear));
        if (Need(12)) results.Add(await ComputeKpi12OpexAsync(fiscalYear));
        return results;
    }


    // ------------------------------------------------------------------
    // Small helpers
    // ------------------------------------------------------------------
    private static KpiLiveScoreResult NotLive(int kpiId, string reason) => new()
    {
        KpiId = kpiId,
        IsLive = false,
        Basis = reason,
    };

    private static KpiLiveScoreResult Live(int kpiId, double? actual, string actualDisplay, double mark, string basis) => new()
    {
        KpiId = kpiId,
        IsLive = true,
        ActualValue = actual,
        ActualDisplay = actualDisplay,
        Mark = mark,
        Basis = basis,
    };

    /// <summary>
    /// Reads a bundled-workbook sheet that has no dedicated typed entity
    /// (cyber_incident, dr_test, change_mgmt) via the same generic "Excel_"
    /// dynamic-snapshot catalog WorkbookDataPageService uses for its charts -
    /// found by the sheet's real name, never by guessing the stored table
    /// key (which carries a workbook-specific prefix). Returns null when the
    /// sheet hasn't been imported (or doesn't exist), so callers can report
    /// "not live" instead of throwing.
    /// </summary>
    private async Task<DatasetData?> FindSheetAsync(string sheetName)
    {
        if (_sheetCache.TryGetValue(sheetName, out var cached))
            return cached;

        var catalog = _catalogCache ??= await _catalog.ListAsync();
        var entry = catalog
            .Where(x => x.SheetName.Equals(sheetName, StringComparison.OrdinalIgnoreCase))
            .MaxBy(x => x.ImportedAtUtc);

        var result = entry is null ? null : await _catalog.ReadAsync(entry.Key);
        _sheetCache[sheetName] = result;
        return result;
    }

    /// <summary>
    /// First number found in a KPI's target text in dim_kpi_master, e.g.
    /// "12 kaizen per year" -> 12. Null when the KPI or a number is absent,
    /// so callers can fall back explicitly rather than silently.
    /// </summary>
    private async Task<double?> ReadNumericTargetAsync(int kpiId)
    {
        var k = await _db.KpiMaster.AsNoTracking().FirstOrDefaultAsync(x => x.KpiId == kpiId);
        if (k is null) return null;
        foreach (var text in new[] { k.TargetDetailed, k.Target })
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var m = System.Text.RegularExpressions.Regex.Match(text, @"\d+(\.\d+)?");
            if (m.Success && double.TryParse(m.Value, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var v))
                return v;
        }
        return null;
    }

    private static string NormFy(string? fy) => (fy ?? "").Replace("/", "").Trim().ToUpperInvariant();

    private static double? ParseNum(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return double.TryParse(raw.Replace("%", "").Trim(), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Number of whole months elapsed since the fiscal year's Apr 1 start, capped 1-12.</summary>
    private static int MonthsElapsedInFiscalYear(DateTime asOfUtc)
    {
        var fyStart = asOfUtc.Month >= 4
            ? new DateTime(asOfUtc.Year, 4, 1)
            : new DateTime(asOfUtc.Year - 1, 4, 1);
        var months = ((asOfUtc.Year - fyStart.Year) * 12) + asOfUtc.Month - fyStart.Month + 1;
        return Math.Clamp(months, 1, 12);
    }

    // ------------------------------------------------------------------
    // KPI 1 - Cyber Risk Incident (target: 0 Cyber Breach Incident)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi1CyberRiskAsync(string fy)
    {
        var sheet = await FindSheetAsync("cyber_incident");
        if (sheet is null)
            return NotLive(1, "No cyber_incident sheet has been imported yet.");

        var rows = sheet.Rows.Where(r => NormFy(r.GetValueOrDefault("fiscal_year")) == NormFy(fy)).ToList();
        if (rows.Count == 0)
            return NotLive(1, $"No cyber_incident records found for {fy}.");

        var major = rows.Sum(r => ParseNum(r.GetValueOrDefault("major_cyber_incident")) ?? 0);
        var closedOnTimeVals = rows
            .Select(r => ParseNum(r.GetValueOrDefault("high_critical_actions_closed_on_time_pct")))
            .Where(v => v.HasValue).Select(v => v!.Value).ToList();
        var avgClosedOnTime = closedOnTimeVals.Count > 0
            ? closedOnTimeVals.Average() / PercentScale.Divisor(closedOnTimeVals.Select(v => (double?)v))
            : 0;

        double mark = major >= 2 ? 1
            : major == 1 ? 2
            : major == 0 && avgClosedOnTime >= 0.98 ? 5
            : major == 0 && avgClosedOnTime >= 0.95 ? 4
            : 3;

        return Live(1, major, $"{major:0} major incident(s)", mark,
            $"Sum of major_cyber_incident across {rows.Count} cyber_incident record(s) for {fy}; " +
            $"average high/critical closed-on-time rate {avgClosedOnTime:P0}.");
    }

    // ------------------------------------------------------------------
    // KPI 2 - Critical IT Service Availability (target: >=97%)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi2UptimeAsync(string fy)
    {
        var rows = await _db.MisMonthly
            .Where(x => x.FY.Replace("/", "") == fy.Replace("/", "") && x.Achieve.HasValue)
            .Select(x => x.Achieve!.Value)
            .ToListAsync();

        if (rows.Count == 0)
            return NotLive(2, $"No MIS_Monthly uptime records found for {fy}.");

        var avg = rows.Average();
        double mark = avg < 0.95 ? 1 : avg < 0.97 ? 2 : avg < 0.98 ? 3 : avg < 0.99 ? 4 : 5;

        return Live(2, avg, $"{avg:P1} average uptime", mark,
            $"Average of the Achieve column across {rows.Count} MIS_Monthly record(s) for {fy}.");
    }

    // ------------------------------------------------------------------
    // KPI 3 - Resilience & Recoverability / Backup and DR (target: 100%)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi3DrAsync(string fy)
    {
        var sheet = await FindSheetAsync("dr_test");
        if (sheet is null)
            return NotLive(3, "No dr_test sheet has been imported yet.");

        // Scoped to the selected fiscal year like every other KPI. This used
        // to score across the full drill history, which meant the mark did
        // not change with the fiscal-year selector and survived clearing the
        // current year's data.
        var rows = sheet.Rows.Where(r => NormFy(r.GetValueOrDefault("fiscal_year")) == NormFy(fy)).ToList();
        if (rows.Count == 0)
            return NotLive(3, $"No DR drill records found for {fy}.");

        // A pass rate needs enough drills to mean anything. With one drill a
        // single pass reads as 100% and scores 5 for resilience, which
        // rewards having barely tested rather than having tested well. Below
        // three drills the figure is reported without a mark.
        const int MinimumDrills = 3;
        if (rows.Count < MinimumDrills)
        {
            var passed = rows.Count(r =>
                (r.GetValueOrDefault("result") ?? "").Trim().Equals("Pass", StringComparison.OrdinalIgnoreCase));
            return new KpiLiveScoreResult
            {
                KpiId = 3,
                IsLive = true,
                ActualValue = rows.Count == 0 ? 0 : passed / (double)rows.Count,
                ActualDisplay = $"{passed}/{rows.Count} drill(s) passed",
                Mark = null,
                Basis = $"Only {rows.Count} DR drill(s) recorded for {fy} - too few to score a "
                        + $"meaningful pass rate (at least {MinimumDrills} needed). "
                        + "Result shown without a mark rather than reporting a misleading 100%."
            };
        }

        var passCount = rows.Count(r =>
            (r.GetValueOrDefault("result") ?? "").Trim().Equals("Pass", StringComparison.OrdinalIgnoreCase));
        var passRate = passCount / (double)rows.Count;

        var rtoTargets = rows.Select(r => ParseNum(r.GetValueOrDefault("rto_target_hours"))).Where(v => v.HasValue).Select(v => v!.Value).ToList();
        var actualRecovery = rows.Select(r => ParseNum(r.GetValueOrDefault("actual_recovery_hours"))).Where(v => v.HasValue).Select(v => v!.Value).ToList();
        var recoveredComfortablyWithinTarget = rtoTargets.Count > 0 && actualRecovery.Count > 0 &&
            actualRecovery.Average() <= rtoTargets.Average() * 0.85;

        double mark = passRate < 0.5 ? 1
            : passRate < 0.8 ? 2
            : passRate < 1.0 ? 3
            : recoveredComfortablyWithinTarget ? 5 : 4;

        return Live(3, passRate, $"{passRate:P0} drill pass rate", mark,
            $"{passCount}/{rows.Count} dr_test drills passed in {fy}.");
    }

    // ------------------------------------------------------------------
    // KPI 4 - Helpdesk response time & Change configuration success rate (target: >=97%)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi4HelpdeskChangeAsync(string fy)
    {
        // HelpdeskTicketEntity has no fiscal-year column, so this half is
        // computed across all imported tickets rather than filtered to one FY.
        var tickets = await _db.HelpdeskTickets.ToListAsync();
        double? helpdeskRate = null;
        if (tickets.Count > 0)
        {
            var resolved = tickets.Count(t =>
                t.Status.Trim().Equals("Resolved", StringComparison.OrdinalIgnoreCase) ||
                t.Status.Trim().Equals("Closed", StringComparison.OrdinalIgnoreCase));
            helpdeskRate = (double)resolved / tickets.Count;
        }

        var changeSheet = await FindSheetAsync("change_mgmt");
        double? changeRate = null;
        var changeRows = changeSheet?.Rows.Where(r => NormFy(r.GetValueOrDefault("fiscal_year")) == NormFy(fy)).ToList()
            ?? new List<Dictionary<string, string>>();
        if (changeRows.Count > 0)
        {
            var totalReq = changeRows.Sum(r => ParseNum(r.GetValueOrDefault("total_change_requests")) ?? 0);
            var successful = changeRows.Sum(r => ParseNum(r.GetValueOrDefault("successful")) ?? 0);
            if (totalReq > 0)
                changeRate = successful / totalReq;
        }

        if (helpdeskRate is null && changeRate is null)
            return NotLive(4, "Neither helpdesk ticket data nor change_mgmt data has been imported yet.");

        var parts = new List<double>();
        if (helpdeskRate.HasValue) parts.Add(helpdeskRate.Value);
        if (changeRate.HasValue) parts.Add(changeRate.Value);
        var rate = parts.Average();

        double mark = rate < 0.94 ? 1 : rate < 0.97 ? 2 : rate < 0.985 ? 3 : rate < 0.995 ? 4 : 5;

        var basisParts = new List<string>();
        if (helpdeskRate.HasValue) basisParts.Add($"helpdesk resolution {helpdeskRate:P1} (all-time, {tickets.Count} tickets)");
        if (changeRate.HasValue) basisParts.Add($"change success {changeRate:P1} ({changeRows.Count} change_mgmt record(s), {fy})");
        else basisParts.Add("change_mgmt data not available");

        return Live(4, rate, $"{rate:P1} combined", mark, "Average of: " + string.Join("; ", basisParts) + ".");
    }


    // ------------------------------------------------------------------
    // KPI 5 - Roadmap on-time delivery (milestone set in configuration)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi5RoadmapAsync()
    {
        var gate = await _db.MisStageGates
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        if (gate is null)
            return NotLive(5, "The roadmap milestone has not been entered on the KPI Data page yet.");

        var status = (gate.Status ?? "").Trim();
        var isDone = status.Equals("Complete", StringComparison.OrdinalIgnoreCase) ||
                     status.Equals("Completed", StringComparison.OrdinalIgnoreCase) ||
                     status.Equals("Approved", StringComparison.OrdinalIgnoreCase);

        if (!isDone)
        {
            // Genuinely live (reflects the real current status) - just not
            // markable yet, exactly like the milestone genuinely isn't due.
            return new KpiLiveScoreResult
            {
                KpiId = 5,
                IsLive = true,
                ActualDisplay = $"Stage-gate status: {status}",
                Mark = null,
                Basis = $"'{_milestone.Name}' is currently '{status}' (due {_milestone.DueText}). " +
                         "Not yet complete, so no mark is assigned - update it on the KPI Data page.",
            };
        }

        DateTime.TryParse(gate.DecisionDate, out var decided);
        var onTime = decided != default && decided <= _milestone.Due;
        double mark = onTime ? 5 : 1;

        return Live(5, null, status, mark,
            $"'{_milestone.Name}' marked '{status}' on {gate.DecisionDate}, " +
            $"which is {(onTime ? "on or before" : "after")} the due date, {_milestone.DueText}.");
    }

    // ------------------------------------------------------------------
    // KPI 6 - Non-Conformance Report (target: 0 Major findings)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi6NonConformanceAsync(string fy)
    {
        var rows = await _db.MisGovernance
            .Where(x => x.FY.Replace("/", "") == fy.Replace("/", "") &&
                        x.Category.Trim().ToLower() == "audit")
            .ToListAsync();

        if (rows.Count == 0)
            return NotLive(6, $"No governance/audit tracking records found for {fy}.");

        var majorFindings = rows.Sum(x => x.ActualValue ?? 0);
        double mark = majorFindings >= 2 ? 1 : majorFindings == 1 ? 2 : majorFindings == 0 ? 5 : 3;

        return Live(6, majorFindings, $"{majorFindings:0} major finding(s)", mark,
            $"Sum of ActualValue across {rows.Count} 'Audit' MisGovernance record(s) for {fy}.");
    }

    // ------------------------------------------------------------------
    // KPI 7 - Number of Safety Accident (target: 0)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi7SafetyAccidentAsync(string fy)
    {
        var allSafetyThisFy = await _db.MisSafety
            .Where(x => x.FY.Replace("/", "") == fy.Replace("/", ""))
            .ToListAsync();

        if (allSafetyThisFy.Count == 0)
            return NotLive(7, $"No safety tracking records found for {fy}.");

        var accidentRows = allSafetyThisFy
            .Where(x => x.Type.Trim().Equals("Accident", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var total = accidentRows.Sum(x => x.Count);
        double mark = total >= 1 ? 1 : 5;

        return Live(7, total, $"{total} accident(s)", mark,
            $"Sum of Count where Type='Accident' for {fy} ({allSafetyThisFy.Count} total MisSafety " +
            "record(s) exist this FY, confirming the table is in active use).");
    }

    // ------------------------------------------------------------------
    // KPI 8 - Hiyari-Hatto submission per person monthly (target: 100% submission)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi8HiyariHattoAsync(string fy)
    {
        var rows = await _db.MisSafety
            .Where(x => x.FY.Replace("/", "") == fy.Replace("/", "") &&
                        x.Type.Replace("-", "").Replace(" ", "").ToLower() == "hiyarihatto")
            .ToListAsync();

        if (rows.Count == 0)
            return NotLive(8, $"No Hiyari-Hatto submission records found for {fy}.");

        var headcount = rows.Select(x => x.Employee).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Count();
        if (headcount == 0)
            return NotLive(8, $"Hiyari-Hatto records exist for {fy} but none identify an employee.");

        // The KPI is explicitly "per person MONTHLY", not a whole-year total, so
        // this computes each month's submission rate (capped at 100% so one
        // busy month can't offset a quiet one) and averages those - not a
        // single FY-wide sum/headcount ratio, which would just keep climbing
        // as more months are added and eventually always hit the cap.
        var monthlyRates = rows
            .GroupBy(x => x.Month)
            .Select(g => Math.Min(1.0, g.Sum(x => x.Count) / (double)headcount))
            .ToList();
        var compliance = monthlyRates.Average();

        // Capped at 4 - a 5 requires documented evidence per the general scoring rules.
        double mark = compliance < 0.7 ? 1 : compliance < 0.95 ? 2 : compliance < 1.0 ? 3 : 4;

        return Live(8, compliance, $"{compliance:P0} average monthly compliance", mark,
            $"Average of ({{month's submissions}} / {headcount} headcount) across {monthlyRates.Count} " +
            $"month(s) in {fy} (MisSafety, Type=HiyariHatto).");
    }

    // ------------------------------------------------------------------
    // KPI 9 - Monthly ChatGPT Utilization (target: 100% user participation, >=10 msgs)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi9ChatGptAsync(string fy)
    {
        var rows = await _db.MisDigitalAdoption
            .Where(x => x.FY.Replace("/", "") == fy.Replace("/", ""))
            .ToListAsync();

        if (rows.Count == 0)
            return NotLive(9, $"No ChatGPT usage records found for {fy}.");

        // Same principle as KPI 8: "monthly utilization" means checking the
        // >=10-messages threshold separately for each month and averaging the
        // resulting participation rate, not summing a user's messages across
        // the whole fiscal year and checking the threshold once.
        var monthlyRates = rows
            .GroupBy(x => x.Month)
            .Select(monthGroup =>
            {
                var perUser = monthGroup.GroupBy(x => x.UserId).Select(u => u.Sum(x => x.MessageCount)).ToList();
                return perUser.Count == 0 ? 0.0 : perUser.Count(v => v >= 10) / (double)perUser.Count;
            })
            .ToList();
        var rate = monthlyRates.Average();

        // Capped at 4 - a 5 requires documented evidence per the general scoring rules.
        double mark = rate < 0.7 ? 1 : rate < 0.95 ? 2 : rate < 1.0 ? 3 : 4;

        return Live(9, rate, $"{rate:P0} average monthly participation", mark,
            $"Average, across {monthlyRates.Count} month(s) in {fy}, of the share of licensed users " +
            "sending >=10 messages that month (MisDigitalAdoption).");
    }

    // ------------------------------------------------------------------
    // KPI 10 - Monthly submission kaizen idea & execution kaizen (target: 12/year)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi10KaizenAsync(string fy)
    {
        var anyThisFy = await _db.MisKaizens.AnyAsync(x => x.FY.Replace("/", "") == fy.Replace("/", ""));
        if (!anyThisFy)
            return NotLive(10, $"No kaizen records found for {fy}.");

        var completed = await _db.MisKaizens.CountAsync(x =>
            x.FY.Replace("/", "") == fy.Replace("/", "") &&
            x.Status.Trim().ToUpper().StartsWith("COMPLET"));

        var monthsElapsed = MonthsElapsedInFiscalYear(DateTime.UtcNow);

        // Annual target read from the imported KPI master ("12 kaizen per
        // year"), so changing the target in the workbook changes the score.
        // 12 is used only if the target text carries no number at all.
        var annualTarget = await ReadNumericTargetAsync(10) ?? 12.0;
        var proRatedTarget = annualTarget * monthsElapsed / 12.0;

        double mark = completed < 0.7 * proRatedTarget ? 1
            : completed < proRatedTarget ? 2
            : completed < 1.2 * proRatedTarget ? 3
            : completed < 1.5 * proRatedTarget ? 4
            : 5;

        return Live(10, completed, $"{completed} completed", mark,
            $"{completed} completed kaizen(s) logged for {fy} vs a pro-rated target of " +
            $"{proRatedTarget:0.#} ({monthsElapsed} of 12 months elapsed in the fiscal year).");
    }

    // ------------------------------------------------------------------
    // KPI 11 - Yearly Training Hours per employee (target: 100% achieved)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi11TrainingAsync(string fy)
    {
        var rows = await _db.MisGovernance
            .Where(x => x.FY.Replace("/", "") == fy.Replace("/", "") &&
                        x.Category.Trim().ToLower() == "training")
            .ToListAsync();

        if (rows.Count == 0)
            return NotLive(11, $"No training-hours tracking records found for {fy}.");

        var ratios = rows
            .Where(x => x.TargetValue is > 0 && x.ActualValue.HasValue)
            .Select(x => x.ActualValue!.Value / x.TargetValue!.Value)
            .ToList();

        if (ratios.Count == 0)
            return NotLive(11, $"Training records exist for {fy} but none have a usable target value.");

        var rawRatio = ratios.Average();

        // Training hours accrue through the year against a full-year target,
        // so a straight Actual/Target ratio always looks artificially low
        // mid-year (e.g. 5 of 12 months in in should look "on track" around
        // ~42%, not "failing" at 42%). Annualise against months elapsed,
        // same principle as KPI 10's kaizen pro-rating.
        var monthsElapsed = MonthsElapsedInFiscalYear(DateTime.UtcNow);
        var avgRatio = rawRatio * 12.0 / monthsElapsed;

        double mark = avgRatio < 0.7 ? 1 : avgRatio < 1.0 ? 2 : avgRatio < 1.2 ? 3 : avgRatio < 1.5 ? 4 : 5;

        return Live(11, avgRatio, $"{avgRatio:P0} of pro-rated target", mark,
            $"Average Actual/Target ratio across {rows.Count} 'Training' MisGovernance record(s) for {fy} " +
            $"({rawRatio:P0} raw), annualised against {monthsElapsed} of 12 months elapsed.");
    }

    // ------------------------------------------------------------------
    // KPI 12 - Controllable MIS OPEX Reduction (target: <=5% i.e. >=5% saving)
    // ------------------------------------------------------------------
    private async Task<KpiLiveScoreResult> ComputeKpi12OpexAsync(string fy)
    {
        var rows = await _db.MisOpex
            .Where(x => x.FY.Replace("/", "") == fy.Replace("/", "") && x.Controllable)
            .ToListAsync();

        if (rows.Count == 0)
            return NotLive(12, $"No controllable OPEX records found for {fy}.");

        var budget = rows.Sum(x => x.BudgetRM ?? 0);
        var actual = rows.Sum(x => x.ActualRM ?? 0);

        if (budget <= 0)
            return NotLive(12, $"Controllable OPEX records exist for {fy} but total budget is zero.");

        var variance = (budget - actual) / budget;
        double mark = variance < 0 ? 1 : variance < 0.05 ? 2 : variance < 0.07 ? 3 : variance < 0.1 ? 4 : 5;

        return Live(12, variance, $"{variance:P1} saving", mark,
            $"(Budget RM{budget:N0} - Actual RM{actual:N0}) / Budget across {rows.Count} controllable " +
            $"MisOpex record(s) for {fy}.");
    }
}
