using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models;
using MIS.KPI.Models.KPI;
using MIS.KPI.Models.MIS;
using MIS.KPI.Models.Support;

namespace MIS.KPI.Services.Import;

/// <summary>
/// Imports known MIS/KPI worksheets into strongly typed database tables.
/// Unknown worksheets are stored as custom JSON data so they are not lost.
///
/// Reads are done by HEADER NAME, not column position, because different
/// exports of the main workbook have reordered / renamed columns
/// over time. This makes the importer resilient to that instead of silently
/// dumping everything into the generic "dynamic dataset" bucket.
/// </summary>
public sealed class ExcelImportService
{
    private readonly AppDbContext _db;
    private readonly DynamicSheetImportService _dynamic;
    private readonly LogService _logs;
    private readonly WorkbookCatalogService _workbooks;

    /// <summary>
    /// Per-entity-type cache of existing row "signatures" (see BuildSignature),
    /// so AddIfNew does not re-scan the table for every imported row. Built by
    /// Prepare and cleared at the start of every ImportAsync.
    /// </summary>
    private readonly Dictionary<Type, HashSet<string>> _signatureCache = new();

    // Typed rows the sheets in this import produced last time, by table.
    private readonly Dictionary<string, HashSet<int>> _previousRows = new();

    // Typed rows added by this import, recorded once they have ids.
    private readonly List<(string SheetKey, string Table, object Entity)> _added = new();
    private string _currentSheetKey = "";

    private readonly ImportedRowTracker _rows;

    public ExcelImportService(
        AppDbContext db,
        DynamicSheetImportService dynamic,
        LogService logs,
        WorkbookCatalogService workbooks,
        ImportedRowTracker rows)
    {
        _rows = rows;
        _db = db;
        _dynamic = dynamic;
        _logs = logs;
        _workbooks = workbooks;
    }

    /// <summary>
    /// Worksheet names (as used by the typed-import switch below, case-insensitive)
    /// that this service knows how to map into strongly typed SQL tables. Used by
    /// the pre-import Navigator preview to tag a sheet "MAPPED" vs "CUSTOM".
    /// </summary>
    public static readonly HashSet<string> KnownSheetNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // --- main workbook (current workbook) ---
        "fact_mis_monthly", "fact_mis_cmonthly", "fact_mis_project", "fact_mis_highlight",
        "fact_mis_kaizen", "fact_mis_kaizen_summary", "fact_mis_scorecard", "fact_mis_security",
        "fact_mis_security_threat", "dim_kpi_target", "dim_kpi_master", "fact_kpi_score_snapshot",
        "fact_helpdesk_ticket",

        // --- Older workbook format (kept for backward compatibility) ---
        "kpiweights", "governance", "safety", "digitaladoption", "opex", "projects",
        "securitythreats", "kaizen", "mis_monthly", "mis_cmonthly", "mis_project",
        "mis_highlight", "mis_kaizen", "mis_target", "mis_scorecard", "mis_security",
        "mis_securitythreat", "mis_sumkaizen"
    };

    public Task<(int Rows, List<string> Warnings)> ImportAsync(Stream stream, string fileName) =>
        ImportAsync(stream, fileName, null, null);

    /// <summary>
    /// Imports a workbook. <paramref name="includeSheets"/> optionally limits the import to
    /// only the named sheets (from the pre-import Navigator dialog's sheet selection); when
    /// null or empty, every sheet is imported as before. <paramref name="excludedColumnsBySheet"/>
    /// optionally drops columns (matched by header text) per sheet, as chosen in the
    /// "Transform Data" step, before the sheet's raw Excel_ snapshot is stored.
    /// </summary>
    public async Task<(int Rows, List<string> Warnings)> ImportAsync(
        Stream stream,
        string fileName,
        string[]? includeSheets,
        Dictionary<string, HashSet<string>>? excludedColumnsBySheet)
    {
        // Fresh cache for this import - a signature set built for a previous,
        // unrelated ImportAsync call must never leak into this one.
        _signatureCache.Clear();
        _previousRows.Clear();
        _added.Clear();

        var warnings = new List<string>();
        var rowsImported = 0;

        var includeSet = includeSheets is { Length: > 0 }
            ? new HashSet<string>(includeSheets, StringComparer.OrdinalIgnoreCase)
            : null;

        using var workbook = new XLWorkbook(stream);

        // What the sheets about to be imported produced last time.
        var tablePrefix = BuildWorkbookTablePrefix(fileName);
        var sheetKeys = workbook.Worksheets
            .Where(x => includeSet is null || includeSet.Contains(x.Name))
            .Select(x => BuildStoredTableName(tablePrefix, x.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var key in sheetKeys)
            foreach (var (table, rowId) in await _rows.GetAsync(key))
            {
                if (!_previousRows.TryGetValue(table, out var ids))
                    _previousRows[table] = ids = [];
                ids.Add(rowId);
            }

        foreach (var worksheet in workbook.Worksheets)
        {
            var sheetName = worksheet.Name.Trim();

            if (includeSet is not null && !includeSet.Contains(worksheet.Name))
                continue;

            IReadOnlySet<string>? excludedColumns = null;
            if (excludedColumnsBySheet is not null &&
                excludedColumnsBySheet.TryGetValue(worksheet.Name, out var excluded))
            {
                excludedColumns = excluded;
            }

            // FIRST: preserve every worksheet losslessly as an Excel_ raw
            // snapshot. Typed imports below are only compatibility/calculation
            // projections and never replace the source workbook data.
            await _dynamic.StoreAsync(worksheet, tablePrefix, excludedColumns);
            var storedTableName = BuildStoredTableName(tablePrefix, worksheet.Name);
            await _workbooks.RegisterAsync(fileName, worksheet.Name, storedTableName);
            _currentSheetKey = storedTableName;

            var imported = sheetName.ToLowerInvariant() switch
            {
                // --- main workbook (current workbook) ---
                "fact_mis_monthly" => ImportFactMisMonthly(worksheet),
                "fact_mis_cmonthly" => ImportFactMisCMonthly(worksheet),
                "fact_mis_project" => ImportFactMisProject(worksheet),
                "fact_mis_highlight" => ImportFactMisHighlight(worksheet),
                "fact_mis_kaizen" => ImportFactMisKaizen(worksheet),
                "fact_mis_kaizen_summary" => ImportFactMisKaizenSummary(worksheet),
                "fact_mis_scorecard" => ImportFactMisScorecard(worksheet),
                "fact_mis_security" => ImportFactMisSecurity(worksheet),
                "fact_mis_security_threat" => ImportFactMisSecurityThreat(worksheet),
                "dim_kpi_target" => ImportDimKpiTarget(worksheet),
                "dim_kpi_master" => ImportDimKpiMaster(worksheet),
                "fact_kpi_score_snapshot" => ImportFactKpiScoreSnapshot(worksheet),
                "fact_helpdesk_ticket" => ImportFactHelpdeskTicket(worksheet),

                // --- Older workbook format (kept for backward compatibility) ---
                "kpiweights" => ImportKpiWeights(worksheet),
                "governance" => ImportGovernance(worksheet),
                "safety" => ImportSafety(worksheet),
                "digitaladoption" => ImportDigitalAdoption(worksheet),
                "opex" => ImportOpex(worksheet),
                "projects" => ImportProjects(worksheet),
                "securitythreats" => ImportFactMisSecurityThreat(worksheet),
                "kaizen" => ImportKaizen(worksheet),
                "mis_monthly" => ImportFactMisMonthly(worksheet),
                "mis_cmonthly" => ImportFactMisCMonthly(worksheet),
                "mis_project" => ImportFactMisProject(worksheet),
                "mis_highlight" => ImportFactMisHighlight(worksheet),
                "mis_kaizen" => ImportFactMisKaizen(worksheet),
                "mis_target" => ImportDimKpiTarget(worksheet),
                "mis_scorecard" => ImportFactMisScorecard(worksheet),
                "mis_security" => ImportFactMisSecurity(worksheet),
                "mis_securitythreat" => ImportFactMisSecurityThreat(worksheet),
                "mis_sumkaizen" => ImportFactMisKaizenSummary(worksheet),

                _ => -1
            };

            if (imported >= 0)
            {
                rowsImported += imported;
                continue;
            }

            // No typed entity exists for this worksheet. It is already fully
            // preserved in the Excel_ snapshot above, so nothing is discarded.
            var rowCount = worksheet.Name.Equals("00_README", StringComparison.OrdinalIgnoreCase)
                ? worksheet.RowsUsed().Count()
                : Math.Max(0, worksheet.RowsUsed().Count() - 1);
            rowsImported += rowCount;
            warnings.Add($"Sheet '{sheetName}' is available in the complete Excel workbook catalog.");
        }

        if (_previousRows.Count > 0)
            PrepareRemaining();

        await _db.SaveChangesAsync();

        // Ids exist only after the save.
        foreach (var key in sheetKeys)
            await _rows.ReplaceAsync(key, _added
                .Where(x => x.SheetKey.Equals(key, StringComparison.OrdinalIgnoreCase))
                .Select(x => (x.Table, (int)x.Entity.GetType().GetProperty("Id")!.GetValue(x.Entity)!)));

        // A sync imports several workbooks with one context; the next one must
        // not meet these rows as tracked entities.
        _db.ChangeTracker.Clear();

        _logs.Add("System", "Import", $"Imported {rowsImported} rows from {fileName}.");
        return (rowsImported, warnings);
    }

    private static string BuildWorkbookTablePrefix(string fileName)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        return "Excel_MIS__" + SanitizeName(baseName, 45) + "__";
    }

    private static string BuildStoredTableName(string prefix, string sheetName)
    {
        var cleanSheet = SanitizeName(sheetName, Math.Max(1, 120 - prefix.Length));
        return prefix + cleanSheet;
    }

    private static string SanitizeName(string value, int maxLength)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(value.Trim(), "[^A-Za-z0-9_]", "_");
        clean = string.IsNullOrWhiteSpace(clean) ? "Workbook" : clean;
        return clean.Length > maxLength ? clean[..maxLength] : clean;
    }

    public async Task ClearAllDataAsync()
    {
        _db.MisMonthly.RemoveRange(_db.MisMonthly);
        _db.MisCMonthly.RemoveRange(_db.MisCMonthly);
        _db.MisProjects.RemoveRange(_db.MisProjects);
        _db.MisHighlights.RemoveRange(_db.MisHighlights);
        _db.MisKaizens.RemoveRange(_db.MisKaizens);
        _db.MisTargets.RemoveRange(_db.MisTargets);
        _db.MisScoreCards.RemoveRange(_db.MisScoreCards);
        _db.MisSecurities.RemoveRange(_db.MisSecurities);
        _db.MisSecurityThreats.RemoveRange(_db.MisSecurityThreats);
        _db.MisSumKaizens.RemoveRange(_db.MisSumKaizens);
        _db.MisGovernance.RemoveRange(_db.MisGovernance);
        _db.MisSafety.RemoveRange(_db.MisSafety);
        _db.MisDigitalAdoption.RemoveRange(_db.MisDigitalAdoption);
        _db.MisOpex.RemoveRange(_db.MisOpex);
        _db.MisKpiWeights.RemoveRange(_db.MisKpiWeights);
        _db.MisStageGates.RemoveRange(_db.MisStageGates);
        _db.KpiMaster.RemoveRange(_db.KpiMaster);
        _db.KpiScoreSnapshots.RemoveRange(_db.KpiScoreSnapshots);
        _db.HelpdeskTickets.RemoveRange(_db.HelpdeskTickets);

        await _db.SaveChangesAsync();
        await _rows.ClearAsync();
    }

    // ------------------------------------------------------------------
    // main workbook - current workbook sheets
    // ------------------------------------------------------------------

    private int ImportFactMisMonthly(IXLWorksheet ws)
    {
        var count = 0;
        var rows = Rows(ws).ToList();
        var achieveScale = Scale(rows, "achieve_pct");
        var targetScale = Scale(rows, "target_obj");
        foreach (var row in rows)
        {
            AddIfNew(_db.MisMonthly, new MisMonthlyEntity
            {
                Title = row.Int("record_id") ?? row.RowIndex,
                Group = row.Str("department_group"),
                Category = FirstNonEmpty(row.Str("kpi_category"), row.Str("kpi_category_detail")),
                FY = row.Str("fiscal_year"),
                Date = row.DateStr("report_date"),
                Column1 = row.Str("kpi_category_detail"),
                Issue = row.Str("issue_notes"),
                TargetObj = row.Dbl("target_obj") / targetScale,
                NotAchieve = row.Dbl("not_achieve_pct") / achieveScale,
                Achieve = row.Dbl("achieve_pct") / achieveScale,
                TotalItemMonthly = row.Dbl("total_item_monthly"),
                AccumulativeMISMonthly = row.Dbl("accumulative_mis_monthly"),
                Column2 = row.Str("cumulative_marker_value_raw"),
                Rootcause = row.Str("rootcause_notes"),
                Impact = "",
                Solution = ""
            });
            count++;
        }

        return count;
    }

    private int ImportFactMisCMonthly(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisCMonthly, new MisCMonthlyEntity
            {
                No = row.Int("record_id") ?? row.RowIndex,
                FY = row.Str("fiscal_year"),
                DataDescription = FirstNonEmpty(row.Str("period_label"), row.Str("data_description")),
                ReportingMonth = FirstNonEmpty(row.DateStr("report_month"), row.DateStr("reporting_month")),
                Cumulative = row.Dbl("cumulative_value") ?? row.Dbl("cumulative"),
                Average = row.Dbl("average_value") ?? row.Dbl("average")
            });
            count++;
        }

        return count;
    }

    private int ImportFactMisProject(IXLWorksheet ws)
    {
        var count = 0;
        var rows = Rows(ws).ToList();
        var planScale = Scale(rows, "plan_percentage");
        var progressScale = Scale(rows, "progress_percentage");
        foreach (var row in rows)
        {
            AddIfNew(_db.MisProjects, new MisProjectEntity
            {
                No = row.Int("sequence_no") ?? row.Int("project_id") ?? row.RowIndex,
                FY = row.Str("fiscal_year"),
                Group = row.Str("department_group"),
                Budgetted = row.Flag01("is_budgeted"),
                Period = row.Str("period"),
                Project = row.Str("project_name"),
                DateStart = row.DateStr("start_date"),
                DateEnd = row.DateStr("end_date"),
                INT = row.Flag01("is_internal"),
                EXT = row.Flag01("is_external"),
                CostSaving = row.Flag01("is_cost_saving"),
                Kaizen = row.Flag01("is_kaizen"),
                PlanPercentage = row.Dbl("plan_percentage") / planScale,
                Progress = row.Dbl("progress_percentage") / progressScale,
                Status = row.Str("status"),
                ProgressNote = row.Str("progress_note"),
                Currency = row.Str("currency"),
                Cost = row.Dbl("cost_amount"),
                Pic = row.Str("person_in_charge"),
                Priority = row.Str("priority")
            });
            count++;
        }

        return count;
    }

    private int ImportFactMisHighlight(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisHighlights, new MisHighlightEntity
            {
                No = row.Int("highlight_id") ?? row.RowIndex,
                FY = row.Str("fiscal_year"),
                Group = row.Str("department_group"),
                Highlight = row.Str("highlight_title"),
                Description = row.Str("description"),
                Date = row.DateStr("highlight_date"),
                Note = row.Str("note"),
                Status = row.Str("status")
            });
            count++;
        }

        return count;
    }

    private int ImportFactMisKaizen(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisKaizens, new MisKaizenEntity
            {
                No = row.Int("kaizen_id") ?? row.RowIndex,
                Date = row.DateStr("kaizen_date"),
                FY = row.Str("fiscal_year"),
                KaizenNo = row.Str("kaizen_no"),
                Group = row.Str("department_group"),
                Pic = row.Str("person_in_charge"),
                Status = row.Str("status"),
                Description = row.Str("description"),
                Purpose = row.Str("purpose"),
                SystemEnhancement = row.Flag01("flag_system_enhancement"),
                Security = row.Flag01("flag_security"),
                FiveS = row.Flag01("flag_5s"),
                Safety = row.Flag01("flag_safety"),
                Quality = row.Flag01("flag_quality"),
                Delivery = row.Flag01("flag_delivery"),
                Cost = row.Flag01("flag_cost"),
                Digital = row.Flag01("flag_digital")
            });
            count++;
        }

        return count;
    }

    private int ImportFactMisKaizenSummary(IXLWorksheet ws)
    {
        var count = 0;
        var rows = Rows(ws).ToList();
        var scale = Scale(rows, "achievement_pct");
        foreach (var row in rows)
        {
            AddIfNew(_db.MisSumKaizens, new MisSumKaizenEntity
            {
                No = row.Int("record_id") ?? row.RowIndex,
                FY = row.Str("fiscal_year"),
                Status = row.Str("summary_label"),
                Plan = row.Dbl("plan_count"),
                Actual = row.Dbl("actual_count"),
                Percentage = row.Dbl("achievement_pct") / scale
            });
            count++;
        }

        return count;
    }

    private int ImportFactMisScorecard(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisScoreCards, new MisScoreCardEntity
            {
                No = row.Int("record_id") ?? row.RowIndex,
                FY = row.Str("fiscal_year"),
                Category = row.Str("category"),
                Group = row.Str("group_label"),
                Date = row.DateStr("record_date"),
                ScorecardIndicator = row.Dbl("scorecard_indicator"),
                Finding = row.Dbl("finding_count"),
                Note = row.Str("note")
            });
            count++;
        }

        return count;
    }

    private int ImportFactMisSecurity(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisSecurities, new MisSecurityEntity
            {
                No = row.Int("record_id") ?? row.RowIndex,
                FY = row.Str("fiscal_year"),
                Group = row.Str("group_label"),
                Description = row.Str("description"),
                Remark = row.Str("remark"),
                Note = row.Str("note"),
                Date = row.DateStr("record_date"),
                Target = row.Dbl("target_value"),
                MonthlyAchievement = row.Dbl("monthly_achievement")
            });
            count++;
        }

        return count;
    }

    private int ImportFactMisSecurityThreat(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            var points = row.Dbl("point_value") ?? row.Dbl("point");
            AddIfNew(_db.MisSecurityThreats, new MisSecurityThreatEntity
            {
                No = row.Int("record_id") ?? row.RowIndex,
                FY = row.Str("fiscal_year"),
                Category = row.Str("category"),
                Group = row.Str("group_label"),
                Threat = FirstNonEmpty(row.Str("threat_type"), row.Str("threat")),
                Date = FirstNonEmpty(row.DateStr("record_date"), row.DateStr("date")),
                Point = points,
                Severity = FirstNonEmpty(row.Str("severity"), points switch
                {
                    >= 25 => "High",
                    >= 15 => "Medium",
                    _ => "Low"
                })
            });
            count++;
        }

        return count;
    }

    private int ImportDimKpiTarget(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            var value = row.Dbl("target_value");
            AddIfNew(_db.MisTargets, new MisTargetEntity
            {
                Target = value,
                FY = FirstNonEmpty(row.Str("fiscal_year"), row.Str("target_type")),
                TargetValue = value
            });
            count++;
        }

        return count;
    }

    private int ImportDimKpiMaster(IXLWorksheet ws)
    {
        var count = 0;
        var rows = Rows(ws).ToList();
        var scale = Scale(rows, "weightage_pct");
        foreach (var row in rows)
        {
            AddIfNew(_db.KpiMaster, new KpiMasterEntity
            {
                KpiId = row.Int("kpi_id") ?? row.RowIndex,
                FiscalYear = row.Str("fiscal_year"),
                MainTask = row.Str("main_task"),
                FocusArea = row.Str("focus_area"),
                ActionPlan = row.Str("action_plan"),
                KpiNameDetailed = row.Str("kpi_name_detailed"),
                TargetDetailed = row.Str("target_detailed"),
                KpiName = row.Str("kpi_name"),
                Target = row.Str("target"),
                WeightagePct = row.Dbl("weightage_pct") / scale,
                CriticalityPriority = row.Str("criticality_priority"),
                CriticalityGroup = row.Str("criticality_group"),
                ReasonForWeightage = row.Str("reason_for_weightage")
            });
            count++;
        }

        return count;
    }

    private int ImportFactKpiScoreSnapshot(IXLWorksheet ws)
    {
        var count = 0;
        var rows = Rows(ws).ToList();
        var scale = Scale(rows, "weightage_pct");
        foreach (var row in rows)
        {
            AddIfNew(_db.KpiScoreSnapshots, new KpiScoreSnapshotEntity
            {
                KpiId = row.Int("kpi_id") ?? 0,
                SnapshotLabel = row.Str("snapshot_label"),
                Mark = row.Dbl("mark"),
                WeightagePct = row.Dbl("weightage_pct") / scale,
                TotalScore = row.Dbl("total_score")
            });
            count++;
        }

        return count;
    }

    private int ImportFactHelpdeskTicket(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.HelpdeskTickets, new HelpdeskTicketEntity
            {
                TicketSeqNo = row.Int("ticket_seq_no") ?? row.RowIndex,
                TrackingId = row.Str("tracking_id"),
                CreatedDate = row.DateStr("created_date"),
                UpdatedDate = row.DateStr("updated_date"),
                ResolvedDate = row.DateStr("resolved_date"),
                RequesterName = row.Str("requester_name"),
                RequesterEmail = row.Str("requester_email"),
                Category = row.Str("category"),
                Priority = FirstNonEmpty(row.Str("priority"), row.Str("ticket_priority_ext")),
                Status = row.Str("status"),
                Subject = row.Str("subject"),
                Message = row.Str("message"),
                Owner = row.Str("owner"),
                TimeWorked = row.Str("time_worked"),
                ContactNo = row.Str("contact_no"),
                Department = row.Str("department"),
                TicketPriorityExt = row.Str("ticket_priority_ext"),
                TicketGroupExt = row.Str("ticket_group_ext"),
                TicketGroupCategoryExt = row.Str("ticket_group_category_ext"),
                TicketGroupCategoryDetail = row.Str("ticket_group_category_detail"),
                TicketUrl = row.Str("ticket_url")
            });
            count++;
        }

        return count;
    }

    // ------------------------------------------------------------------
    // Simple sheets. Columns are matched by name, so "BudgetRM", "budget_rm"
    // and "Budget RM" are the same column and the order does not matter.
    // ------------------------------------------------------------------

    private int ImportKpiWeights(IXLWorksheet ws)
    {
        var rows = Rows(ws).ToList();
        var weightScale = Scale(rows, "weight");
        var count = 0;
        foreach (var row in rows)
        {
            var kpiName = row.Str("kpi_name");
            if (string.IsNullOrWhiteSpace(kpiName))
                continue;

            AddIfNew(_db.MisKpiWeights, new MisKpiWeightEntity
            {
                FY = row.Str("fiscal_year"),
                Month = row.Str("month"),
                KpiName = kpiName,
                Weight = (row.Dbl("weight") ?? 0) / weightScale,
                RawResult = row.Dbl("raw_result"),
                Score = row.Int("score"),
                HasMajorIncident = row.Yes("has_major_incident"),
                RecoveredLate = row.Yes("recovered_late"),
                Evidence = row.Str("evidence")
            });
            count++;
        }

        return count;
    }

    private int ImportGovernance(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisGovernance, new MisGovernanceEntity
            {
                FY = row.Str("fiscal_year"),
                Category = row.Str("category"),
                Owner = row.Str("owner"),
                TargetValue = row.Dbl("target_value"),
                ActualValue = row.Dbl("actual_value"),
                Status = row.Str("status")
            });
            count++;
        }

        return count;
    }

    private int ImportSafety(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisSafety, new MisSafetyEntity
            {
                FY = row.Str("fiscal_year"),
                Month = row.Str("month"),
                Type = row.Str("type"),
                Employee = row.Str("employee"),
                Count = row.Int("count") ?? 0,
                Status = row.Str("status")
            });
            count++;
        }

        return count;
    }

    private int ImportDigitalAdoption(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisDigitalAdoption, new MisDigitalAdoptionEntity
            {
                FY = row.Str("fiscal_year"),
                Month = row.Str("month"),
                UserId = row.Str("user_id"),
                MessageCount = row.Int("message_count") ?? 0
            });
            count++;
        }

        return count;
    }

    private int ImportOpex(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisOpex, new MisOpexEntity
            {
                FY = row.Str("fiscal_year"),
                Month = row.Str("month"),
                CostCategory = row.Str("cost_category"),
                BudgetRM = row.Dbl("budget_rm"),
                ActualRM = row.Dbl("actual_rm"),
                Controllable = row.Yes("controllable")
            });
            count++;
        }

        return count;
    }

    private int ImportProjects(IXLWorksheet ws)
    {
        var rows = Rows(ws).ToList();
        var planScale = Scale(rows, "plan_percentage");
        var progressScale = Scale(rows, "progress");
        foreach (var row in rows)
        {
            AddIfNew(_db.MisProjects, new MisProjectEntity
            {
                No = row.RowIndex,
                FY = row.Str("fiscal_year"),
                Project = row.Str("project"),
                Period = row.Str("period"),
                DateStart = row.DateStr("date_start"),
                DateEnd = row.DateStr("date_end"),
                PlanPercentage = row.Dbl("plan_percentage") / planScale,
                Progress = row.Dbl("progress") / progressScale,
                Status = row.Str("status"),
                ProgressNote = row.Str("progress_note")
            });
        }

        return rows.Count;
    }

    private int ImportKaizen(IXLWorksheet ws)
    {
        var count = 0;
        foreach (var row in Rows(ws))
        {
            AddIfNew(_db.MisKaizens, new MisKaizenEntity
            {
                No = row.RowIndex,
                FY = row.Str("fiscal_year"),
                Date = row.DateStr("date"),
                KaizenNo = row.Str("kaizen_no"),
                Group = row.Str("group"),
                Pic = row.Str("pic"),
                Status = row.Str("status"),
                Description = row.Str("description")
            });
            count++;
        }

        return count;
    }

    // ------------------------------------------------------------------
    // Header-based row reader for the current workbook
    // ------------------------------------------------------------------

    /// <summary>
    /// Wraps a data row together with a header-name -> column-number map so
    /// values can be looked up by column name instead of position.
    /// </summary>
    private sealed class HeaderRow
    {
        private readonly IXLRow _row;
        private readonly IReadOnlyDictionary<string, int> _map;

        public HeaderRow(IXLRow row, IReadOnlyDictionary<string, int> map, int rowIndex)
        {
            _row = row;
            _map = map;
            RowIndex = rowIndex;
        }

        /// <summary>1-based position of this row among the data rows (fallback id).</summary>
        public int RowIndex { get; }

        private IXLCell? Cell(string column) =>
            _map.TryGetValue(HeaderKey(column), out var idx) ? _row.Cell(idx) : null;

        public string Str(string column) => Cell(column) is { } cell ? ExcelText.Of(cell).Trim() : "";

        public double? Dbl(string column)
        {
            var cell = Cell(column);
            if (cell is null || cell.IsEmpty()) return null;
            if (cell.TryGetValue<double>(out var value)) return value;

            // Text such as "97%", "1,250" or "RM 300".
            var text = cell.GetString().Replace(",", "").Replace("%", "")
                .Replace("RM", "", StringComparison.OrdinalIgnoreCase).Trim();
            return double.TryParse(text, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out value) ? value : null;
        }

        /// <summary>True for 1, TRUE, YES or Y.</summary>
        public bool Yes(string column) => Flag01(column) is "YES" or "Y" or "TRUE";

        public int? Int(string column)
        {
            var cell = Cell(column);
            if (cell is null || cell.IsEmpty()) return null;
            if (cell.TryGetValue<int>(out var i)) return i;
            if (cell.TryGetValue<double>(out var d)) return (int)Math.Round(d);
            return null;
        }

        public string DateStr(string column)
        {
            var cell = Cell(column);
            if (cell is null || cell.IsEmpty()) return "";

            if (cell.TryGetValue<DateTime>(out var date))
                return date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

            return cell.GetString().Trim();
        }

        /// <summary>Reads a 1/0 (or TRUE/FALSE, YES/NO) flag column as "YES"/"NO".</summary>
        public string Flag01(string column)
        {
            var cell = Cell(column);
            if (cell is null || cell.IsEmpty()) return "";

            if (cell.TryGetValue<double>(out var d)) return d != 0 ? "YES" : "NO";
            if (cell.TryGetValue<bool>(out var b)) return b ? "YES" : "NO";

            var s = cell.GetString().Trim();
            if (s == "1") return "YES";
            if (s == "0") return "NO";
            return s.ToUpperInvariant();
        }
    }

    private static IEnumerable<HeaderRow> Rows(IXLWorksheet worksheet)
    {
        var usedRows = worksheet.RowsUsed().ToList();
        if (usedRows.Count == 0)
            yield break;

        // A single-cell first row above a wider one is a title, not the header
        // (the same rule DynamicSheetImportService applies to the raw copy).
        var headerIndex = usedRows.Count > 1
                          && usedRows[0].CellsUsed().Count() <= 1
                          && usedRows[1].CellsUsed().Count() >= 2 ? 1 : 0;
        var headerRow = usedRows[headerIndex];
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in headerRow.CellsUsed())
        {
            var name = HeaderKey(cell.GetString());
            if (!string.IsNullOrEmpty(name) && !map.ContainsKey(name))
                map[name] = cell.Address.ColumnNumber;
        }

        var index = 0;
        foreach (var row in usedRows.Skip(headerIndex + 1))
        {
            index++;
            yield return new HeaderRow(row, map, index);
        }
    }

    /// <summary>"Budget RM", "BudgetRM" and "budget_rm" all become "budgetrm".</summary>
    private static string HeaderKey(string header)
    {
        var key = string.Concat(header.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return key == "fy" ? "fiscalyear" : key;
    }

    /// <summary>100 when the column holds plain percentages (97), 1 when it holds fractions (0.97).</summary>
    private static double Scale(IEnumerable<HeaderRow> rows, string column) =>
        PercentScale.Divisor(rows.Select(row => row.Dbl(column)));

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    // ------------------------------------------------------------------
    // Shared helpers
    // ------------------------------------------------------------------

    /// <summary>
    /// Adds a row to a typed table. Rows this sheet produced last time are
    /// removed first, so an edited workbook replaces its old figures. A row
    /// identical to one imported from another workbook is not added twice.
    /// </summary>
    private void AddIfNew<TEntity>(DbSet<TEntity> set, TEntity entity)
        where TEntity : class
    {
        var properties = SignatureProperties<TEntity>();

        if (!Prepare(set).Contains(BuildSignature(entity, properties)))
        {
            set.Add(entity);
            _added.Add((_currentSheetKey, TableNameOf<TEntity>(), entity));
        }
    }

    /// <summary>
    /// Runs once per typed table per import: drops the stale rows and returns
    /// the signatures of the rows that stay. Part of the same SaveChanges as
    /// the new rows, so a failed import leaves the old figures in place.
    /// </summary>
    private HashSet<string> Prepare<TEntity>(DbSet<TEntity> set) where TEntity : class
    {
        if (_signatureCache.TryGetValue(typeof(TEntity), out var signatures))
            return signatures;

        var stale = _previousRows.TryGetValue(TableNameOf<TEntity>(), out var ids) ? ids : [];
        var idProperty = typeof(TEntity).GetProperty("Id")!;
        var properties = SignatureProperties<TEntity>();
        var existing = set.AsNoTracking().ToList();

        set.RemoveRange(existing.Where(x => stale.Contains((int)idProperty.GetValue(x)!)).ToList());

        signatures = existing
            .Where(x => !stale.Contains((int)idProperty.GetValue(x)!))
            .Select(x => BuildSignature(x, properties))
            .ToHashSet();

        _signatureCache[typeof(TEntity)] = signatures;
        return signatures;
    }

    /// <summary>
    /// Clears tables whose sheet now has no rows, which AddIfNew never reaches.
    /// </summary>
    private void PrepareRemaining()
    {
        Prepare(_db.MisMonthly); Prepare(_db.MisCMonthly); Prepare(_db.MisProjects);
        Prepare(_db.MisHighlights); Prepare(_db.MisKaizens); Prepare(_db.MisSumKaizens);
        Prepare(_db.MisScoreCards); Prepare(_db.MisSecurities); Prepare(_db.MisSecurityThreats);
        Prepare(_db.MisTargets); Prepare(_db.KpiMaster); Prepare(_db.KpiScoreSnapshots);
        Prepare(_db.HelpdeskTickets); Prepare(_db.MisKpiWeights); Prepare(_db.MisGovernance);
        Prepare(_db.MisSafety); Prepare(_db.MisDigitalAdoption); Prepare(_db.MisOpex);
    }

    private static System.Reflection.PropertyInfo[] SignatureProperties<TEntity>() =>
        typeof(TEntity).GetProperties().Where(x => x.Name != "Id" && x.CanRead).ToArray();

    // EF names each table after its DbSet property.
    private static string TableNameOf<TEntity>() where TEntity : class =>
        typeof(AppDbContext).GetProperties().First(x => x.PropertyType == typeof(DbSet<TEntity>)).Name;

    private static string BuildSignature<TEntity>(
        TEntity entity,
        IReadOnlyList<System.Reflection.PropertyInfo> properties)
    {
        return string.Join("|", properties.Select(property =>
            property.GetValue(entity)?.ToString() ?? ""));
    }
}
