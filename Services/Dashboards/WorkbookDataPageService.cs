using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Models.Dashboard;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Services.Dashboards;

/// <summary>
/// Presents the actual imported Excel workbook through the existing dashboard
/// pages. This service deliberately reads from DataCatalogService so both
/// strongly typed sheets and unknown/dynamic sheets are visible in the UI.
///
/// Each dashboard page (ItPerformance, ItProject, Cybersecurity, Sustainable,
/// ManagementCommittee) is deliberately classified against a specific set of
/// imported sheets via PageSheets, and each page gets its own metric cards
/// and breakdown chart computed from ITS OWN data below - this is what keeps
/// the five pages meaningfully different instead of all rendering the same
/// generic "here are some tables" view.
/// </summary>
public sealed class WorkbookDataPageService
{
    private readonly DataCatalogService _catalog;

    /// <summary>
    /// Which sheets each dashboard page reads, by original Excel tab name (see
    /// SheetNameOf), never by the stored table key, which carries a
    /// workbook-specific prefix. A sheet that was not imported is skipped.
    /// </summary>
    private static readonly Dictionary<string, string[]> PageSheets =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["ItPerformance"] = new[]
            {
                "fact_mis_monthly", "fact_mis_cmonthly", "fact_mis_scorecard", "dim_kpi_target"
            },
            ["ItProject"] = new[]
            {
                "fact_mis_project", "fact_mis_kaizen", "fact_mis_highlight", "fact_mis_kaizen_summary",
                "objective_breakdown",
                "roadmap_digitalization", "action_master", "action_progress"
            },
            ["Cybersecurity"] = new[]
            {
                "fact_mis_security", "fact_mis_security_threat",
                "cyber_incident",
                "objective_breakdown",
                "roadmap_cybersecurity"
            },
            ["Sustainable"] = new[]
            {
                "fact_opex_budget_line", "fact_annual_budget", "fact_mis_kaizen", "fact_mis_kaizen_summary",
                "fact_mis_project",
                "fact_helpdesk_ticket",
                "dr_test", "change_mgmt", "governance", "digitaladoption", "opex",
                "objective_breakdown",
                "capex_line_item", "capex_budget_quarterly", "opex_category",
                "opex_budget_quarterly", "budget_summary", "opex_saving_plan"
            },
            ["Safety"] = new[]
            {
                "Safety", "safety"
            },
            ["ManagementCommittee"] = new[]
            {
                "dim_kpi_master", "fact_kpi_score_snapshot",
                "fact_kpi_scoring_rubric", "dim_scoring_scale",
                "dim_scoring_general_rule", "dim_department_policy",
                "dim_department_group", "dim_kpi_target",
                "fact_mis_monthly", "fact_mis_scorecard",
                "org_position",
                "org_headcount_history"
            }
        };

    /// <summary>Tailwind accent color per page, used by the views/partials.</summary>
    private static readonly Dictionary<string, string> PageAccentColor =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["ItPerformance"] = "sky",
            ["ItProject"] = "violet",
            ["Cybersecurity"] = "rose",
            ["Sustainable"] = "emerald",
            ["Safety"] = "orange",
            ["ManagementCommittee"] = "amber"
        };

    public WorkbookDataPageService(DataCatalogService catalog)
    {
        _catalog = catalog;
    }

    public async Task<WorkbookDataPageViewModel> GetPageAsync(
        string pageKey,
        string fiscalYear = "FY2627",
        int sampleRowsPerDataset = 0)
    {
        var catalog = await _catalog.ListAsync();

        var selectedKeys = PageSheets.TryGetValue(pageKey, out var keys)
            ? keys
            : Array.Empty<string>();

        // If an expected dynamic table does not exist, it is simply skipped.
        // The page still renders with whatever the workbook actually contains.
        var selected = catalog
            .Where(x => selectedKeys.Contains(SheetNameOf(x), StringComparer.OrdinalIgnoreCase))
            // One entry per sheet: the raw sheet wins over the typed table of the
            // same name, and the newest workbook wins over older copies.
            .GroupBy(SheetNameOf, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.SheetName.Length > 0)
                .ThenByDescending(x => x.ImportedAtUtc)
                .First())
            .ToList();

        // If a sheet was renamed or the workbook contains an additional sheet
        // not classified for this page, never render an empty page. Use every
        // lossless Excel_ snapshot as the fallback.
        if (selected.Count == 0)
        {
            selected = catalog
                .Where(x => x.Key.StartsWith("Excel_", StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var model = new WorkbookDataPageViewModel
        {
            FiscalYear = fiscalYear,
            PageKey = pageKey,
            PageDescription = DescriptionFor(pageKey),
            DatasetCount = selected.Count,
            TotalRows = selected.Sum(x => x.RowCount),
            AccentColor = PageAccentColor.TryGetValue(pageKey, out var color) ? color : "teal"
        };

        foreach (var dataset in selected)
        {
            var data = await _catalog.ReadAsync(dataset.Key);
            if (data is null)
                continue;

            model.Datasets.Add(new WorkbookDatasetSection
            {
                Key = dataset.Key,
                Label = dataset.Label,
                SheetName = dataset.SheetName,
                Source = dataset.Source,
                RowCount = dataset.RowCount,
                Headers = data.Headers,
                Rows = sampleRowsPerDataset > 0
                    ? data.Rows.Take(sampleRowsPerDataset).ToList()
                    : data.Rows.ToList()
            });
        }

        // The tables on the page show the sheets as imported; the figures are
        // worked out from a copy with column names and percentages aligned.
        var figures = model.Datasets.Select(ForCalculation).ToList();

        model.Metrics = BuildMetrics(pageKey, figures, fiscalYear);
        model.Charts = BuildCharts(pageKey, figures, fiscalYear);
        model.Exceptions = BuildExceptions(pageKey, figures, fiscalYear);

        return model;
    }

    public async Task<List<DatasetInfo>> GetOtherDatasetsAsync(
        string pageKey,
        string fiscalYear = "FY2627")
    {
        var catalog = await _catalog.ListAsync();

        var selectedKeys = PageSheets.TryGetValue(pageKey, out var keys)
            ? keys
            : Array.Empty<string>();

        return catalog
            .Where(x => !selectedKeys.Contains(SheetNameOf(x), StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(x => x.RowCount)
            .ToList();
    }

    /// <summary>
    /// Recovers the original Excel tab name from a catalog entry so pages can
    /// be classified independently of which workbook file the sheet came
    /// from. Known typed tables (e.g. "MisProjects") have no "Excel: " label
    /// prefix and are returned as-is; raw/dynamic sheets are labelled
    /// "Excel: {sheetName}" by DataCatalogService.
    /// </summary>
    private static string SheetNameOf(DatasetInfo dataset) =>
        string.IsNullOrWhiteSpace(dataset.SheetName) ? dataset.Label : dataset.SheetName;

    private static string SheetNameOf(WorkbookDatasetSection dataset) =>
        string.IsNullOrWhiteSpace(dataset.SheetName) ? dataset.Label : dataset.SheetName;

    // Column names used without underscores in some workbooks ("FY", "BudgetRM").
    private static readonly Dictionary<string, string> ColumnAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fy"] = "fiscal_year", ["fiscalyear"] = "fiscal_year",
        ["userid"] = "user_id", ["messagecount"] = "message_count",
        ["budgetrm"] = "budget_rm", ["actualrm"] = "actual_rm",
        ["targetvalue"] = "target_value", ["actualvalue"] = "actual_value"
    };

    /// <summary>
    /// A copy of the dataset with aliased columns under their standard name and
    /// every percentage column as a fraction (see PercentScale).
    /// </summary>
    private static WorkbookDatasetSection ForCalculation(WorkbookDatasetSection source)
    {
        var rows = source.Rows
            .Select(row => new Dictionary<string, string>(row, StringComparer.OrdinalIgnoreCase))
            .ToList();

        foreach (var header in source.Headers)
        {
            var key = string.Concat(header.Where(char.IsLetterOrDigit));
            if (!ColumnAliases.TryGetValue(key, out var standard) || header.Equals(standard, StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var row in rows)
                row.TryAdd(standard, row.GetValueOrDefault(header, ""));
        }

        foreach (var header in source.Headers.Where(x => IsPercentColumn(source, x)))
        {
            if (PercentScale.Divisor(rows.Select(row => ParseDouble(row.GetValueOrDefault(header)))) == 1)
                continue;

            foreach (var row in rows)
                if (ParseDouble(row.GetValueOrDefault(header)) is { } value)
                    row[header] = (value / 100).ToString("R", CultureInfo.InvariantCulture);
        }

        return new WorkbookDatasetSection
        {
            Key = source.Key, Label = source.Label, SheetName = source.SheetName, Source = source.Source,
            RowCount = source.RowCount, Headers = source.Headers, Rows = rows
        };
    }

    private static bool IsPercentColumn(WorkbookDatasetSection dataset, string header)
    {
        var name = header.ToLowerInvariant();
        return name.EndsWith("_pct") || name.EndsWith("_percentage")
            || name is "pct_complete" or "pct_utilized" or "target_obj"
            || (name is "target_value" or "primary_value"
                && SheetNameOf(dataset).Equals("objective_breakdown", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Text flags as typed: 1, TRUE, YES, Y.</summary>
    private static bool IsYes(string? value) =>
        (value ?? "").Trim().ToUpperInvariant() is "1" or "TRUE" or "YES" or "Y";

    private static bool IsHiyariHatto(string? type) =>
        string.Concat((type ?? "").Where(char.IsLetter)).Equals("HiyariHatto", StringComparison.OrdinalIgnoreCase);

    private static string DescriptionFor(string pageKey) =>
        pageKey switch
        {
            "ItPerformance" => "Operational KPI performance, monthly achievement, cumulative trends and scorecard records from the imported Excel workbook.",
            "ItProject" => "IT project delivery, Kaizen initiatives and highlights from the imported Excel workbook.",
            "Cybersecurity" => "Cybersecurity controls, threat records and security-related KPI data from the imported Excel workbook.",
            "Sustainable" => "OPEX, CAPEX budget and cost-saving information from the imported Excel workbook.",
            "Safety" => "Workplace safety accidents and Hiyari-Hatto (near-miss) submission records.",
            "ManagementCommittee" => "KPI master, scoring rules, department policy and management decision data from the imported Excel workbook.",
            _ => "Imported Excel workbook data."
        };

    // ----------------------------------------------------------------
    // Metric cards - one set per page, computed from THAT page's own
    // datasets and real column names (previously these looked up dataset
    // keys like "MisProjects"/"MisOpex" which never matched the actual
    // "Excel_fact_..." keys, so the extra card silently showed 0 or never
    // rendered at all).
    // ----------------------------------------------------------------
    private static List<WorkbookDataMetric> BuildMetrics(
        string pageKey,
        IReadOnlyList<WorkbookDatasetSection> datasets,
        string fiscalYear)
    {
        // Starts empty on purpose. The former "Datasets on this page" and
        // "Rows represented" cards described the plumbing rather than the
        // business, and appeared on every page ahead of the figures that
        // actually matter. Each page adds its own meaningful metrics below.
        var metrics = new List<WorkbookDataMetric>();

        switch (pageKey)
        {
            case "ItPerformance":
                {
                    var monthly = Find(datasets, "Excel_fact_mis_monthly");
                    if (monthly is not null)
                    {
                        var achieve = NumericColumn(monthly, "achieve_pct");
                        if (achieve.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Average KPI achievement",
                                Dataset = DatasetLine(monthly, achieve.Count, "rows with a numeric achieve_pct"),
                                Formula = "Average achieve_pct = \u03a3 achieve_pct \u00f7 number of rows",
                                Working = AverageWorking(achieve, percent: true),
                                Rule = FractionRule(0.9, 0.5),
                                Value = FormatPercent(achieve.Average()),
                                Detail = $"Across {achieve.Count:N0} monthly KPI records",
                                Status = CardStatusEvaluator.FromFraction(achieve.Average())
                            });
                        }

                        var categoryList = monthly
                            .Rows.Select(r => r.GetValueOrDefault("kpi_category", ""))
                            .Where(v => !string.IsNullOrWhiteSpace(v))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();
                        var categories = categoryList.Count;

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "KPI categories tracked",
                            Dataset = DatasetLine(monthly),
                            Formula = "Count of distinct kpi_category values (case-insensitive, blanks ignored)",
                            Working = DistinctWorking(categoryList),
                            Rule = ReferenceRule,
                            Value = categories.ToString("N0"),
                            Detail = "Distinct categories in monthly reporting"
                        });
                    }

                    var kpiDefinitions = Find(datasets, "kpi_definition");
                    if (kpiDefinitions is not null)
                    {
                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "KPI definitions",
                            Dataset = DatasetLine(kpiDefinitions),
                            Formula = "Number of rows in kpi_definition",
                            Working = RowsWorking(kpiDefinitions.RowCount),
                            Rule = ReferenceRule,
                            Value = kpiDefinitions.RowCount.ToString("N0"),
                            Detail = "Full KPI framework from kpi_definition"
                        });
                    }

                    var fyResult = Find(datasets, "kpi_fy_result");
                    if (fyResult is not null)
                    {
                        var rowsForFy = ForFiscalYear(fyResult, fiscalYear).ToList();
                        var basis = rowsForFy;   // selected fiscal year only - no cross-year fallback
                        var achieved = basis.Count(r =>
                            r.GetValueOrDefault("status", "").Contains("Achieved", StringComparison.OrdinalIgnoreCase));

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "KPIs achieved" + $" ({fiscalYear})",
                            Dataset = DatasetLine(fyResult, basis.Count, $"fiscal_year = {fiscalYear}"),
                            Formula = "Rows whose status contains \"Achieved\" \u00f7 rows for the fiscal year",
                            Working = RatioWorking(achieved, basis.Count, "Achieved rows", $"Rows in {fiscalYear}"),
                            Rule = FractionRule(0.9, 0.5),
                            Value = $"{achieved} / {basis.Count}",
                            Detail = "kpi_fy_result rows with status = Achieved",
                            Status = CardStatusEvaluator.FromRatio(achieved, basis.Count)
                        });
                    }

                    var objectiveSummary = Find(datasets, "objective_summary");
                    if (objectiveSummary is not null && objectiveSummary.Rows.Count > 0)
                    {
                        var latest = objectiveSummary.Rows
                            .OrderByDescending(r => r.GetValueOrDefault("fiscal_year"))
                            .First();

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Department objective status",
                            Dataset = DatasetLine(objectiveSummary, 1, "newest fiscal_year row only"),
                            Formula = "Status word of the newest objective_summary row (sorted by fiscal_year)",
                            Working = $"Newest row: {latest.GetValueOrDefault("fiscal_year")}\nTarget: {latest.GetValueOrDefault("target")}\n" +
                                      $"Actual (FY average): {latest.GetValueOrDefault("actual_fy_avg")}\nStatus: {latest.GetValueOrDefault("status")}",
                            Rule = TextRule,
                            Value = latest.GetValueOrDefault("status", "-"),
                            Detail = $"{latest.GetValueOrDefault("fiscal_year")}: " +
                                     $"target {latest.GetValueOrDefault("target")}, " +
                                     $"actual {latest.GetValueOrDefault("actual_fy_avg")}",
                            // The workbook writes the verdict out in words here
                            // ("Achieved", "Not Achieved", "In Progress"), so take it
                            // rather than second-guessing it from the numbers.
                            Status = CardStatusEvaluator.FromText(latest.GetValueOrDefault("status"))
                        });
                    }
                    break;
                }

            case "ItProject":
                {
                    var project = Find(datasets, "Excel_fact_mis_project");
                    if (project is not null)
                    {
                        var completed = project.Rows.Count(row =>
                            row.TryGetValue("status", out var value) &&
                            StatusWords.IsComplete(value));

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Completed projects",
                            Dataset = DatasetLine(project),
                            Formula = "Count of rows whose status is \"Complete\" or \"Completed\"",
                            Working = RatioWorking(completed, project.RowCount, "Complete", "All project rows"),
                            Rule = FractionRule(0.8, 0.01),
                            Value = completed.ToString("N0"),
                            Detail = $"Out of {project.RowCount:N0} project records",
                            Status = CardStatusEvaluator.FromRatio(completed, project.RowCount, 0.8, 0.01)
                        });

                        var progress = NumericColumn(project, "progress_percentage");
                        if (progress.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Average project progress",
                                Dataset = DatasetLine(project, progress.Count, "rows with a numeric progress_percentage"),
                                Formula = "Average progress_percentage = \u03a3 progress_percentage \u00f7 number of rows",
                                Working = AverageWorking(progress, percent: true),
                                Rule = FractionRule(0.9, 0.4),
                                Value = FormatPercent(progress.Average()),
                                Detail = "Across all listed projects",
                                Status = CardStatusEvaluator.FromFraction(progress.Average(), 0.9, 0.4)
                            });
                        }
                    }

                    var kaizen = Find(datasets, "Excel_fact_mis_kaizen");
                    if (kaizen is not null)
                    {
                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Kaizen initiatives",
                            Dataset = DatasetLine(kaizen),
                            Formula = "Number of rows in fact_mis_kaizen",
                            Working = RowsWorking(kaizen.RowCount),
                            Rule = ReferenceRule,
                            Value = kaizen.RowCount.ToString("N0"),
                            Detail = "Improvement initiatives logged"
                        });
                    }

                    var digitalization = Find(datasets, "roadmap_digitalization");
                    if (digitalization is not null)
                    {
                        var completed = digitalization.Rows.Count(r =>
                            r.GetValueOrDefault("status", "").Contains("Completed", StringComparison.OrdinalIgnoreCase));

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Digitalization milestones completed",
                            Dataset = DatasetLine(digitalization, null, "all fiscal years"),
                            Formula = "Rows whose status contains \"Completed\" \u00f7 all milestone rows",
                            Working = RatioWorking(completed, digitalization.RowCount, "Completed", "All milestones"),
                            Rule = FractionRule(0.9, 0.4),
                            Value = $"{completed} / {digitalization.RowCount}",
                            Detail = "roadmap_digitalization milestones across all fiscal years",
                            Status = CardStatusEvaluator.FromRatio(completed, digitalization.RowCount, 0.9, 0.4)
                        });
                    }

                    var actionProgress = Find(datasets, "action_progress");
                    if (actionProgress is not null)
                    {
                        var rowsForFy = ForFiscalYear(actionProgress, fiscalYear).ToList();
                        var basis = rowsForFy;   // selected fiscal year only - no cross-year fallback
                        var pct = basis
                            .Select(r => ParseDouble(r.GetValueOrDefault("pct_complete")))
                            .Where(v => v.HasValue).Select(v => v!.Value).ToList();

                        if (pct.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Average action completion" + $" ({fiscalYear})",
                                Dataset = DatasetLine(actionProgress, pct.Count, $"fiscal_year = {fiscalYear}, numeric pct_complete"),
                                Formula = "Average pct_complete = \u03a3 pct_complete \u00f7 number of rows",
                                Working = AverageWorking(pct, percent: true),
                                Rule = FractionRule(0.9, 0.4),
                                Value = FormatPercent(pct.Average()),
                                Detail = $"Across {pct.Count:N0} action_progress records",
                                Status = CardStatusEvaluator.FromFraction(pct.Average(), 0.9, 0.4)
                            });
                        }
                    }

                    var actionMaster = Find(datasets, "action_master");
                    if (actionMaster is not null)
                    {
                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Action items defined",
                            Dataset = DatasetLine(actionMaster),
                            Formula = "Number of rows in action_master",
                            Working = RowsWorking(actionMaster.RowCount),
                            Rule = ReferenceRule,
                            Value = actionMaster.RowCount.ToString("N0"),
                            Detail = "Improvement/preventive action catalog"
                        });
                    }
                    break;
                }

            case "Cybersecurity":
                {
                    var threats = Find(datasets, "Excel_fact_mis_security_threat");
                    metrics.Add(new WorkbookDataMetric
                    {
                        Label = "Threat records",
                        Dataset = threats is null ? "fact_mis_security_threat - not imported" : DatasetLine(threats),
                        Formula = "Number of rows in fact_mis_security_threat",
                        Working = RowsWorking(threats?.RowCount ?? 0),
                        Rule = ReferenceRule,
                        Value = (threats?.RowCount ?? 0).ToString("N0"),
                        Detail = "Imported security-threat rows"
                    });

                    if (threats is not null)
                    {
                        var points = NumericColumn(threats, "point_value");
                        if (points.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Total threat point value",
                                Dataset = DatasetLine(threats, points.Count, "rows with a numeric point_value"),
                                Formula = "Total = \u03a3 point_value",
                                Working = SumWorking(points, "N0"),
                                Rule = ReferenceRule,
                                Value = points.Sum().ToString("N0"),
                                Detail = "Sum across all logged threats"
                            });
                        }
                    }

                    var tickets = Find(datasets, "Excel_fact_helpdesk_ticket");
                    if (tickets is not null)
                    {
                        var open = tickets.Rows.Count(row =>
                            row.TryGetValue("status", out var value) &&
                            !value.Equals("Resolved", StringComparison.OrdinalIgnoreCase) &&
                            !value.Equals("Closed", StringComparison.OrdinalIgnoreCase));

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Open helpdesk tickets",
                            Dataset = DatasetLine(tickets),
                            Formula = "Tickets whose status is neither Resolved nor Closed (colour is judged on the resolved share)",
                            Working = OpenTicketsWorking(open, tickets.RowCount),
                            Rule = "Resolved share: Green \u2265 95%\nAmber 80% to < 95%\nRed < 80%",
                            Value = open.ToString("N0"),
                            Detail = $"Out of {tickets.RowCount:N0} total tickets",
                            // Judged on the share of the queue still open, not the
                            // raw count - 40 open out of 2,000 is a healthy desk,
                            // 40 out of 45 is not.
                            Status = CardStatusEvaluator.FromRatio(
                                tickets.RowCount - open, tickets.RowCount, 0.95, 0.8)
                        });
                    }

                    var cyberRoadmap = Find(datasets, "roadmap_cybersecurity");
                    if (cyberRoadmap is not null)
                    {
                        var completed = cyberRoadmap.Rows.Count(r =>
                            r.GetValueOrDefault("status", "").Contains("Completed", StringComparison.OrdinalIgnoreCase));
                        var delayed = cyberRoadmap.Rows.Count(r =>
                            r.GetValueOrDefault("status", "").Contains("Delayed", StringComparison.OrdinalIgnoreCase));

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Cybersecurity roadmap milestones completed",
                            Dataset = DatasetLine(cyberRoadmap, null, "all fiscal years"),
                            Formula = "Rows whose status contains \"Completed\" \u00f7 all milestone rows",
                            Working = RatioWorking(completed, cyberRoadmap.RowCount, "Completed", "All milestones"),
                            Rule = FractionRule(0.9, 0.4),
                            Value = $"{completed} / {cyberRoadmap.RowCount}",
                            Detail = "roadmap_cybersecurity milestones across all fiscal years",
                            Status = CardStatusEvaluator.FromRatio(completed, cyberRoadmap.RowCount, 0.9, 0.4)
                        });

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Delayed cybersecurity milestones",
                            Dataset = DatasetLine(cyberRoadmap, null, "all fiscal years"),
                            Formula = "Count of rows whose status contains \"Delayed\"",
                            Working = $"Delayed = {delayed:N0} of {cyberRoadmap.RowCount:N0} milestone(s)",
                            Rule = "Green: none delayed\nRed: any delayed",
                            Value = delayed.ToString("N0"),
                            Detail = "Milestones currently marked Delayed",
                            // A delayed security milestone is already past its date,
                            // so there is no amber band here: none or attention.
                            Status = delayed == 0 ? CardStatus.Good : CardStatus.Bad
                        });

                        var domainList = cyberRoadmap.Rows
                            .Select(r => r.GetValueOrDefault("domain", ""))
                            .Where(v => !string.IsNullOrWhiteSpace(v))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();
                        var domains = domainList.Count;

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Cybersecurity domains covered",
                            Dataset = DatasetLine(cyberRoadmap),
                            Formula = "Count of distinct domain values (case-insensitive, blanks ignored)",
                            Working = DistinctWorking(domainList),
                            Rule = ReferenceRule,
                            Value = domains.ToString("N0"),
                            Detail = "Distinct governance/risk domains in the roadmap"
                        });
                    }
                    break;
                }

            case "Sustainable":
                {
                    var opex = Find(datasets, "Excel_fact_opex_budget_line");
                    if (opex is not null)
                    {
                        var budget = NumericColumn(opex, "budget_rm");
                        var saving = NumericColumn(opex, "estimated_saving_rm");

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "OPEX budget",
                            Dataset = DatasetLine(opex, budget.Count, "rows with a numeric budget_rm"),
                            Formula = "Total = \u03a3 budget_rm (RM)",
                            Working = SumWorking(budget, "N0"),
                            Rule = ReferenceRule,
                            Value = "RM " + budget.Sum().ToString("N0"),
                            Detail = $"Across {opex.RowCount:N0} OPEX budget lines"
                        });

                        if (saving.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Estimated savings",
                                Dataset = DatasetLine(opex, saving.Count, "rows with a numeric estimated_saving_rm"),
                                Formula = "Total = \u03a3 estimated_saving_rm (RM)",
                                Working = SumWorking(saving, "N0"),
                                Rule = ReferenceRule,
                                Value = "RM " + saving.Sum().ToString("N0"),
                                Detail = "Estimated cost-saving opportunity"
                            });
                        }
                    }

                    var amp = Find(datasets, "Excel_fact_annual_budget");
                    if (amp is not null)
                    {
                        var balance = NumericColumn(amp, "balance_rm");
                        if (balance.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Annual budget balance",
                                Dataset = DatasetLine(amp, balance.Count, "rows with a numeric balance_rm"),
                                Formula = "Total = \u03a3 balance_rm (RM)",
                                Working = SumWorking(balance, "N0"),
                                Rule = ReferenceRule,
                                Value = "RM " + balance.Sum().ToString("N0"),
                                Detail = "Remaining annual/CAPEX balance"
                            });
                        }
                    }

                    var capex = Find(datasets, "capex_budget_quarterly");
                    if (capex is not null)
                    {
                        var rowsForFy = ForFiscalYear(capex, fiscalYear).ToList();
                        var basis = rowsForFy;   // selected fiscal year only - no cross-year fallback
                        var budgeted = basis.Select(r => ParseDouble(r.GetValueOrDefault("budgeted_rm"))).Where(v => v.HasValue).Sum(v => v!.Value);
                        var actual = basis.Select(r => ParseDouble(r.GetValueOrDefault("actual_spend_rm"))).Where(v => v.HasValue).Sum(v => v!.Value);

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "CAPEX budget" + $" ({fiscalYear})",
                            Dataset = DatasetLine(capex, basis.Count, $"fiscal_year = {fiscalYear}"),
                            Formula = "Budget = \u03a3 budgeted_rm; Actual = \u03a3 actual_spend_rm; Utilisation = Actual \u00f7 Budget",
                            Working = UtilisationWorking(budgeted, actual),
                            Rule = UtilisationRule,
                            Value = "RM " + budgeted.ToString("N0"),
                            Detail = "RM " + actual.ToString("N0") + " actual spend, capex_budget_quarterly",
                            Status = CardStatusEvaluator.FromUtilisation(actual, budgeted)
                        });
                    }

                    var opexQuarterly = Find(datasets, "opex_budget_quarterly");
                    if (opexQuarterly is not null)
                    {
                        var rowsForFy = ForFiscalYear(opexQuarterly, fiscalYear).ToList();
                        var basis = rowsForFy;   // selected fiscal year only - no cross-year fallback
                        var budgeted = basis.Select(r => ParseDouble(r.GetValueOrDefault("budgeted_rm"))).Where(v => v.HasValue).Sum(v => v!.Value);
                        var actual = basis.Select(r => ParseDouble(r.GetValueOrDefault("actual_spend_rm"))).Where(v => v.HasValue).Sum(v => v!.Value);

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "OPEX budget" + $" ({fiscalYear})",
                            Dataset = DatasetLine(opexQuarterly, basis.Count, $"fiscal_year = {fiscalYear}"),
                            Formula = "Budget = \u03a3 budgeted_rm; Actual = \u03a3 actual_spend_rm; Utilisation = Actual \u00f7 Budget",
                            Working = UtilisationWorking(budgeted, actual),
                            Rule = UtilisationRule,
                            Value = "RM " + budgeted.ToString("N0"),
                            Detail = "RM " + actual.ToString("N0") + " actual spend, opex_budget_quarterly",
                            Status = CardStatusEvaluator.FromUtilisation(actual, budgeted)
                        });
                    }

                    var opexJustification = Find(datasets, "opex_saving_plan");
                    if (opexJustification is not null)
                    {
                        var saving = NumericColumn(opexJustification, "estimated_saving_rm");
                        if (saving.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Planned OPEX savings",
                                Dataset = DatasetLine(opexJustification, saving.Count, "rows with a numeric estimated_saving_rm"),
                                Formula = "Total = \u03a3 estimated_saving_rm (RM)",
                                Working = SumWorking(saving, "N0"),
                                Rule = ReferenceRule,
                                Value = "RM " + saving.Sum().ToString("N0"),
                                Detail = "Sum of planned controllable OPEX savings"
                            });
                        }
                    }

                    var budgetSummary = Find(datasets, "budget_summary");
                    if (budgetSummary is not null)
                    {
                        var rowsForFy = ForFiscalYear(budgetSummary, fiscalYear).ToList();
                        foreach (var row in rowsForFy)
                        {
                            var utilized = ParseDouble(row.GetValueOrDefault("pct_utilized"));
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = $"{row.GetValueOrDefault("budget_type")} utilization ({fiscalYear})",
                                Dataset = DatasetLine(budgetSummary, rowsForFy.Count, $"fiscal_year = {fiscalYear}"),
                                Formula = "pct_utilized of the budget_summary row for this budget type",
                                Working = utilized.HasValue
                                    ? $"pct_utilized = {Num(utilized.Value)} \u2192 {FormatPercent(utilized.Value)}"
                                    : $"No pct_utilized on this row - status word: {row.GetValueOrDefault("status")}",
                                Rule = utilized.HasValue ? UtilisationRule : TextRule,
                                Value = utilized.HasValue ? FormatPercent(utilized.Value) : row.GetValueOrDefault("status", "-"),
                                Detail = $"Status: {row.GetValueOrDefault("status")} - {row.GetValueOrDefault("notes")}",
                                // Spending inside the budget is the good outcome, so
                                // this is an inverted target, not a "higher is better"
                                // achievement percentage. Where the sheet gives no
                                // number, fall back to the status word it does give.
                                Status = utilized.HasValue
                                    ? CardStatusEvaluator.FromUtilisation(utilized.Value, 1)
                                    : CardStatusEvaluator.FromText(row.GetValueOrDefault("status"))
                            });
                        }
                    }
                    break;
                }

            case "Safety":
                {
                    var safety = Find(datasets, "Safety");
                    if (safety is not null)
                    {
                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Safety / Hiyari-Hatto records",
                            Dataset = DatasetLine(safety),
                            Formula = "Number of rows in the Safety sheet (accidents and near-miss reports)",
                            Working = RowsWorking(safety.RowCount),
                            Rule = ReferenceRule,
                            Value = safety.RowCount.ToString("N0"),
                            Detail = "Logged accident and near-miss (Hiyari-Hatto) entries"
                        });

                        var counts = NumericColumn(safety, "Count");
                        if (counts.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Total incidents logged",
                                Dataset = DatasetLine(safety, counts.Count, "rows with a numeric Count"),
                                Formula = "Total = \u03a3 Count",
                                Working = SumWorking(counts, "N0"),
                                Rule = "Green: nothing logged\nAmber: anything logged (near-miss reports are not judged as failures)",
                                Value = counts.Sum().ToString("N0"),
                                Detail = "Sum of the Count column across all Safety records",
                                // The Safety sheet mixes accidents with Hiyari-Hatto
                                // near-miss reports, where MORE reports is the healthy
                                // signal. Without a column separating the two this can
                                // only honestly say "nothing logged" vs "worth a look" -
                                // it deliberately does not go red on a near-miss count.
                                Status = counts.Sum() == 0 ? CardStatus.Good : CardStatus.Watch
                            });
                        }
                    }
                    break;
                }

            case "ManagementCommittee":
                {
                    var kpis = Find(datasets, "Excel_dim_kpi_master");
                    metrics.Add(new WorkbookDataMetric
                    {
                        Label = "KPI master items",
                        Dataset = kpis is null ? "dim_kpi_master - not imported" : DatasetLine(kpis),
                        Formula = "Number of rows in dim_kpi_master",
                        Working = RowsWorking(kpis?.RowCount ?? 0),
                        Rule = ReferenceRule,
                        Value = (kpis?.RowCount ?? 0).ToString("N0"),
                        Detail = "Imported KPI definitions"
                    });

                    var snapshot = Find(datasets, "Excel_fact_kpi_score_snapshot");
                    if (snapshot is not null)
                    {
                        var scores = NumericColumn(snapshot, "total_score");
                        if (scores.Count > 0)
                        {
                            metrics.Add(new WorkbookDataMetric
                            {
                                Label = "Average KPI score",
                                Dataset = DatasetLine(snapshot, scores.Count, "rows with a numeric total_score"),
                                Formula = "Average total_score = \u03a3 total_score \u00f7 number of rows",
                                Working = AverageWorking(scores, percent: false),
                                Rule = "Green: \u2265 3\nAmber: 2 to < 3\nRed: < 2",
                                Value = scores.Average().ToString("N2"),
                                Detail = "Latest KPI score snapshot",
                                Status = CardStatusEvaluator.FromMark(scores.Average())
                            });
                        }
                    }

                    var departments = Find(datasets, "Excel_dim_department_group");
                    if (departments is not null)
                    {
                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Department groups",
                            Dataset = DatasetLine(departments),
                            Formula = "Number of rows in dim_department_group",
                            Working = RowsWorking(departments.RowCount),
                            Rule = ReferenceRule,
                            Value = departments.RowCount.ToString("N0"),
                            Detail = "Groups covered by governance policy"
                        });
                    }

                    var plan = Find(datasets, "kpi_plan");
                    if (plan is not null)
                    {
                        var weightage = NumericColumn(plan, "weightage_pct");
                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Planned KPIs",
                            Dataset = DatasetLine(plan),
                            Formula = "Number of rows in kpi_plan; weightage total = \u03a3 weightage_pct",
                            Working = RowsWorking(plan.RowCount) + (weightage.Count > 0
                                ? "\nWeightage " + SumWorking(weightage, "N4") + " \u2192 " + FormatPercent(weightage.Sum())
                                : ""),
                            Rule = ReferenceRule,
                            Value = plan.RowCount.ToString("N0"),
                            Detail = weightage.Count > 0
                                ? $"Weightage totals {FormatPercent(weightage.Sum())}"
                                : "KPIs in the plan"
                        });
                    }

                    var appendix = Find(datasets, "kpi_appendix");
                    if (appendix is not null)
                    {
                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "KPI appendix review items",
                            Dataset = DatasetLine(appendix),
                            Formula = "Number of rows in kpi_appendix",
                            Working = RowsWorking(appendix.RowCount),
                            Rule = ReferenceRule,
                            Value = appendix.RowCount.ToString("N0"),
                            Detail = "KPIs under review"
                        });
                    }

                    var headcount = Find(datasets, "org_headcount_history");
                    if (headcount is not null)
                    {
                        var rowsForFy = ForFiscalYear(headcount, fiscalYear).ToList();
                        var basis = rowsForFy;   // selected fiscal year only - no cross-year fallback
                        var filled = basis.Count(r =>
                            r.GetValueOrDefault("status", "").Equals("Filled", StringComparison.OrdinalIgnoreCase));

                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Positions filled" + $" ({fiscalYear})",
                            Dataset = DatasetLine(headcount, basis.Count, $"fiscal_year = {fiscalYear}"),
                            Formula = "Rows whose status is \"Filled\" out of the rows for the fiscal year",
                            Working = RatioWorking(filled, basis.Count, "Filled", $"Positions in {fiscalYear}"),
                            Rule = FractionRule(0.9, 0.7),
                            Value = $"{filled} / {basis.Count}",
                            Detail = "org_headcount_history status = Filled",
                            Status = CardStatusEvaluator.FromRatio(filled, basis.Count, 0.9, 0.7)
                        });
                    }

                    var rootCause = Find(datasets, "objective_root_cause");
                    if (rootCause is not null)
                    {
                        metrics.Add(new WorkbookDataMetric
                        {
                            Label = "Open root-cause actions",
                            Dataset = DatasetLine(rootCause),
                            Formula = "Number of rows in objective_root_cause",
                            Working = RowsWorking(rootCause.RowCount),
                            Rule = "Green: none on file\nAmber: any on file",
                            Value = rootCause.RowCount.ToString("N0"),
                            Detail = "Root causes with a recommendation on file",
                            Status = rootCause.RowCount == 0 ? CardStatus.Good : CardStatus.Watch
                        });
                    }
                    break;
                }
        }

        return metrics;
    }

    // ----------------------------------------------------------------
    // Category-specific breakdown chart - this is what gives each page
    // its own visual identity instead of every page being "just a table".
    // ----------------------------------------------------------------
    private static WorkbookCategoryChartViewModel? BuildLegacyChart(
        string pageKey,
        IReadOnlyList<WorkbookDatasetSection> datasets,
        string fiscalYear)
    {
        switch (pageKey)
        {
            case "ItPerformance":
                {
                    var monthly = Find(datasets, "Excel_fact_mis_monthly");
                    if (monthly is null)
                    {
                        var fyResult = Find(datasets, "kpi_fy_result");
                        if (fyResult is null) return null;

                        var byStatus = fyResult.Rows
                            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("status")))
                            .GroupBy(r => r["status"], StringComparer.OrdinalIgnoreCase)
                            .Select(g => new { Status = g.Key, Count = g.Count() })
                            .OrderByDescending(x => x.Count)
                            .ToList();

                        if (byStatus.Count == 0) return null;

                        return new WorkbookCategoryChartViewModel
                        {
                            Title = "KPI FY results by status",
                            Description = "kpi_fy_result records grouped by achievement status, all fiscal years",
                            ChartType = "doughnut",
                            Labels = byStatus.Select(x => x.Status).ToList(),
                            Series = new() { ["KPI results"] = byStatus.Select(x => (double)x.Count).ToList() }
                        };
                    }

                    var grouped = monthly.Rows
                        .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("kpi_category")))
                        .GroupBy(r => r["kpi_category"], StringComparer.OrdinalIgnoreCase)
                        .Select(g => new
                        {
                            Category = g.Key,
                            Avg = g.Select(r => ParseDouble(r.GetValueOrDefault("achieve_pct")))
                                    .Where(v => v.HasValue).Select(v => v!.Value * 100).DefaultIfEmpty(0).Average()
                        })
                        .OrderByDescending(x => x.Avg)
                        .Take(10)
                        .ToList();

                    if (grouped.Count == 0) return null;

                    return new WorkbookCategoryChartViewModel
                    {
                        Title = "Average achievement by KPI category",
                        Description = "Average monthly achievement % per KPI category",
                        ChartType = "bar",
                        Labels = grouped.Select(x => x.Category).ToList(),
                        Series = new() { ["Achievement %"] = grouped.Select(x => Math.Round(x.Avg, 1)).ToList() }
                    };
                }

            case "ItProject":
                {
                    var project = Find(datasets, "Excel_fact_mis_project");
                    if (project is null)
                    {
                        var digitalization = Find(datasets, "roadmap_digitalization");
                        if (digitalization is null) return null;

                        var byStatus = digitalization.Rows
                            .Select(r => r.GetValueOrDefault("status", "Unknown"))
                            .Select(v => string.IsNullOrWhiteSpace(v) ? "Unknown" : v)
                            .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                            .Select(g => new { Status = g.Key, Count = g.Count() })
                            .OrderByDescending(x => x.Count)
                            .ToList();

                        if (byStatus.Count == 0) return null;

                        return new WorkbookCategoryChartViewModel
                        {
                            Title = "Digitalization milestones by status",
                            Description = "roadmap_digitalization milestones grouped by delivery status, all fiscal years",
                            ChartType = "doughnut",
                            Labels = byStatus.Select(x => x.Status).ToList(),
                            Series = new() { ["Milestones"] = byStatus.Select(x => (double)x.Count).ToList() }
                        };
                    }

                    var grouped = project.Rows
                        .Select(r => r.GetValueOrDefault("status", "Unknown"))
                        .Select(v => string.IsNullOrWhiteSpace(v) ? "Unknown" : v)
                        .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                        .Select(g => new { Status = g.Key, Count = g.Count() })
                        .OrderByDescending(x => x.Count)
                        .ToList();

                    if (grouped.Count == 0) return null;

                    return new WorkbookCategoryChartViewModel
                    {
                        Title = "Projects by status",
                        Description = "Count of IT project records grouped by delivery status",
                        ChartType = "doughnut",
                        Labels = grouped.Select(x => x.Status).ToList(),
                        Series = new() { ["Projects"] = grouped.Select(x => (double)x.Count).ToList() }
                    };
                }

            case "Cybersecurity":
                {
                    var threats = Find(datasets, "Excel_fact_mis_security_threat");
                    if (threats is null)
                    {
                        var cyberRoadmap = Find(datasets, "roadmap_cybersecurity");
                        if (cyberRoadmap is null) return null;

                        var byDomain = cyberRoadmap.Rows
                            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("domain")))
                            .GroupBy(r => r["domain"], StringComparer.OrdinalIgnoreCase)
                            .Select(g => new { Domain = g.Key, Count = g.Count() })
                            .OrderByDescending(x => x.Count)
                            .ToList();

                        if (byDomain.Count == 0) return null;

                        return new WorkbookCategoryChartViewModel
                        {
                            Title = "Cybersecurity roadmap milestones by domain",
                            Description = "roadmap_cybersecurity milestones grouped by governance/risk domain, all fiscal years",
                            ChartType = "bar",
                            Labels = byDomain.Select(x => x.Domain).ToList(),
                            Series = new() { ["Milestones"] = byDomain.Select(x => (double)x.Count).ToList() }
                        };
                    }

                    var grouped = threats.Rows
                        .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("threat_type")))
                        .GroupBy(r => r["threat_type"], StringComparer.OrdinalIgnoreCase)
                        .Select(g => new
                        {
                            Type = g.Key,
                            Count = g.Count()
                        })
                        .OrderByDescending(x => x.Count)
                        .Take(10)
                        .ToList();

                    if (grouped.Count == 0) return null;

                    return new WorkbookCategoryChartViewModel
                    {
                        Title = "Top threat types",
                        Description = "Most frequently logged threat types (top 10)",
                        ChartType = "bar",
                        Labels = grouped.Select(x => x.Type).ToList(),
                        Series = new() { ["Occurrences"] = grouped.Select(x => (double)x.Count).ToList() }
                    };
                }

            case "Sustainable":
                {
                    var opex = Find(datasets, "Excel_fact_opex_budget_line");
                    if (opex is null)
                    {
                        var opexQuarterly = Find(datasets, "opex_budget_quarterly");
                        if (opexQuarterly is null) return null;

                        var rowsForFy = ForFiscalYear(opexQuarterly, fiscalYear).ToList();
                        var basis = rowsForFy;   // selected fiscal year only - no cross-year fallback

                        var groupedOpexQuarterly = basis
                            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("category_id")))
                            .GroupBy(r => r["category_id"], StringComparer.OrdinalIgnoreCase)
                            .Select(g => new
                            {
                                Category = g.Key,
                                Budget = g.Select(r => ParseDouble(r.GetValueOrDefault("budgeted_rm"))).Where(v => v.HasValue).Sum(v => v!.Value),
                                Actual = g.Select(r => ParseDouble(r.GetValueOrDefault("actual_spend_rm"))).Where(v => v.HasValue).Sum(v => v!.Value)
                            })
                            .OrderByDescending(x => x.Budget)
                            .ToList();

                        if (groupedOpexQuarterly.Count == 0) return null;

                        return new WorkbookCategoryChartViewModel
                        {
                            Title = "OPEX budget vs actual spend by category" + $" ({fiscalYear})",
                            Description = "opex_budget_quarterly, budgeted vs actual (RM) per opex_category",
                            ChartType = "bar",
                            Labels = groupedOpexQuarterly.Select(x => x.Category).ToList(),
                            Series = new()
                            {
                                ["Budgeted (RM)"] = groupedOpexQuarterly.Select(x => Math.Round(x.Budget, 0)).ToList(),
                                ["Actual spend (RM)"] = groupedOpexQuarterly.Select(x => Math.Round(x.Actual, 0)).ToList()
                            }
                        };
                    }

                    var grouped = opex.Rows
                        .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("budget_category")))
                        .GroupBy(r => r["budget_category"], StringComparer.OrdinalIgnoreCase)
                        .Select(g => new
                        {
                            Category = g.Key,
                            Budget = g.Select(r => ParseDouble(r.GetValueOrDefault("budget_rm"))).Where(v => v.HasValue).Sum(v => v!.Value),
                            Saving = g.Select(r => ParseDouble(r.GetValueOrDefault("estimated_saving_rm"))).Where(v => v.HasValue).Sum(v => v!.Value)
                        })
                        .OrderByDescending(x => x.Budget)
                        .ToList();

                    if (grouped.Count == 0) return null;

                    return new WorkbookCategoryChartViewModel
                    {
                        Title = "OPEX budget vs estimated savings",
                        Description = "Budget (RM) and estimated savings, by budget category",
                        ChartType = "bar",
                        Labels = grouped.Select(x => x.Category).ToList(),
                        Series = new()
                        {
                            ["Budget (RM)"] = grouped.Select(x => Math.Round(x.Budget, 0)).ToList(),
                            ["Estimated saving (RM)"] = grouped.Select(x => Math.Round(x.Saving, 0)).ToList()
                        }
                    };
                }

            case "ManagementCommittee":
                {
                    var kpis = Find(datasets, "Excel_dim_kpi_master");
                    if (kpis is null)
                    {
                        var plan = Find(datasets, "kpi_plan");
                        if (plan is null) return null;

                        var groupedPlan = plan.Rows
                            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("criticality_group")))
                            .GroupBy(r => r["criticality_group"], StringComparer.OrdinalIgnoreCase)
                            .Select(g => new
                            {
                                Group = g.Key,
                                Weightage = g.Select(r => ParseDouble(r.GetValueOrDefault("weightage_pct")))
                                             .Where(v => v.HasValue).Sum(v => v!.Value * 100)
                            })
                            .OrderByDescending(x => x.Weightage)
                            .ToList();

                        if (groupedPlan.Count == 0) return null;

                        return new WorkbookCategoryChartViewModel
                        {
                            Title = "Planned KPI weightage by criticality group",
                            Description = "kpi_plan, total weightage % assigned per criticality group",
                            ChartType = "bar",
                            Labels = groupedPlan.Select(x => x.Group).ToList(),
                            Series = new() { ["Weightage %"] = groupedPlan.Select(x => Math.Round(x.Weightage, 1)).ToList() }
                        };
                    }

                    var grouped = kpis.Rows
                        .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("criticality_group")))
                        .GroupBy(r => r["criticality_group"], StringComparer.OrdinalIgnoreCase)
                        .Select(g => new
                        {
                            Group = g.Key,
                            Weightage = g.Select(r => ParseDouble(r.GetValueOrDefault("weightage_pct")))
                                         .Where(v => v.HasValue).Sum(v => v!.Value * 100)
                        })
                        .OrderByDescending(x => x.Weightage)
                        .ToList();

                    if (grouped.Count == 0) return null;

                    return new WorkbookCategoryChartViewModel
                    {
                        Title = "KPI weightage by criticality group",
                        Description = "Total weightage % assigned per criticality group",
                        ChartType = "bar",
                        Labels = grouped.Select(x => x.Group).ToList(),
                        Series = new() { ["Weightage %"] = grouped.Select(x => Math.Round(x.Weightage, 1)).ToList() }
                    };
                }

            default:
                return null;
        }
    }

    /// <summary>
    /// Builds the full chart set for a page: the original single chart from
    /// BuildLegacyChart (kept as-is, untouched), plus one chart per newly
    /// added sheet that BuildLegacyChart predates and never covered. Charts
    /// that can't be built from missing/empty data are simply omitted, same
    /// rule as BuildLegacyChart.
    /// </summary>
    private static List<WorkbookCategoryChartViewModel> BuildCharts(
        string pageKey,
        IReadOnlyList<WorkbookDatasetSection> datasets,
        string fiscalYear)
    {
        var charts = new List<WorkbookCategoryChartViewModel>();

        // ItPerformance's trend chart goes first - ahead of BuildLegacyChart's
        // category breakdown - because "is uptime trending up or down, and
        // when did it dip below target" is the question an availability KPI
        // page should answer before anything else.
        if (pageKey == "ItPerformance")
            AddIfNotNull(charts, BuildMonthlyUptimeChart(datasets, fiscalYear));

        var legacy = BuildLegacyChart(pageKey, datasets, fiscalYear);
        if (legacy is not null)
            charts.Add(legacy);

        switch (pageKey)
        {
            case "Cybersecurity":
                AddIfNotNull(charts, BuildCyberIncidentChart(datasets, fiscalYear));
                AddIfNotNull(charts, BuildDeptObjectiveSecurityChart(datasets, fiscalYear));
                break;

            case "Sustainable":
                AddIfNotNull(charts, BuildDrTestChart(datasets));
                AddIfNotNull(charts, BuildChangeMgmtChart(datasets, fiscalYear));
                AddIfNotNull(charts, BuildGovernanceChart(datasets, fiscalYear));
                AddIfNotNull(charts, BuildDigitalAdoptionChart(datasets, fiscalYear));
                AddIfNotNull(charts, BuildOpexMonthlyChart(datasets, fiscalYear));
                break;

            case "Safety":
                AddIfNotNull(charts, BuildSafetyAccidentChart(datasets, fiscalYear));
                AddIfNotNull(charts, BuildHiyariHattoChart(datasets, fiscalYear));
                break;
        }

        return charts;
    }

    private static void AddIfNotNull(List<WorkbookCategoryChartViewModel> list, WorkbookCategoryChartViewModel? chart)
    {
        if (chart is not null)
            list.Add(chart);
    }

    /// <summary>Groups a dataset's rows by month, using the given date column, in chronological order.</summary>
    private static List<(string MonthLabel, List<Dictionary<string, string>> Rows)> GroupByMonth(
        WorkbookDatasetSection dataset, string dateColumn)
    {
        return dataset.Rows
            .Select(r => new { Row = r, Date = TryParseDate(r.GetValueOrDefault(dateColumn)) })
            .Where(x => x.Date.HasValue)
            .GroupBy(x => new DateTime(x.Date!.Value.Year, x.Date.Value.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => (g.Key.ToString("MMM yy", CultureInfo.InvariantCulture), g.Select(x => x.Row).ToList()))
            .ToList();
    }

    private static DateTime? TryParseDate(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;

    /// <summary>
    /// KPI 2's primary chart: average achieved uptime % against the average
    /// target % for that same month, from fact_mis_monthly's real columns
    /// (report_date, achieve_pct, target_obj). Two series on one line chart
    /// so a dip below target is visible immediately, not just inferable from
    /// a single current-period mark.
    /// </summary>
    private static WorkbookCategoryChartViewModel? BuildMonthlyUptimeChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "fact_mis_monthly");
        if (sheet is null) return null;

        var rowsForFy = ForFiscalYear(sheet, fiscalYear).ToList();
        if (rowsForFy.Count == 0) return null;

        var byMonth = GroupByMonth(
            new WorkbookDatasetSection { Rows = rowsForFy, Headers = sheet.Headers },
            "report_date");

        if (byMonth.Count == 0) return null;

        var achieved = byMonth.Select(m =>
        {
            var vals = m.Rows.Select(r => ParseDouble(r.GetValueOrDefault("achieve_pct")))
                .Where(v => v.HasValue).Select(v => v!.Value * 100).ToList();
            return vals.Count > 0 ? Math.Round(vals.Average(), 1) : 0;
        }).ToList();

        var target = byMonth.Select(m =>
        {
            var vals = m.Rows.Select(r => ParseDouble(r.GetValueOrDefault("target_obj")))
                .Where(v => v.HasValue).Select(v => v!.Value * 100).ToList();
            return vals.Count > 0 ? Math.Round(vals.Average(), 1) : 0;
        }).ToList();

        return new WorkbookCategoryChartViewModel
        {
            Title = "Monthly uptime vs target",
            Description = "fact_mis_monthly, average achieved % against the average target % each month - underlies KPI 2",
            ChartType = "line",
            Labels = byMonth.Select(m => m.MonthLabel).ToList(),
            Series = new()
            {
                ["Achieved %"] = achieved,
                ["Target %"] = target
            }
        };
    }

    /// <summary>
    /// Records that missed target this fiscal year, newest first - the
    /// "what needs attention" table that sits ahead of the full raw dump.
    /// Only ItPerformance defines one today; every other page gets an empty
    /// list back.
    /// </summary>
    private static List<WorkbookExceptionRow> BuildExceptions(
        string pageKey,
        IReadOnlyList<WorkbookDatasetSection> datasets,
        string fiscalYear)
    {
        if (pageKey != "ItPerformance")
            return new List<WorkbookExceptionRow>();

        var sheet = Find(datasets, "fact_mis_monthly");
        if (sheet is null)
            return new List<WorkbookExceptionRow>();

        return ForFiscalYear(sheet, fiscalYear)
            .Select(r => new
            {
                Row = r,
                Date = TryParseDate(r.GetValueOrDefault("report_date")),
                Achieve = ParseDouble(r.GetValueOrDefault("achieve_pct")),
                Target = ParseDouble(r.GetValueOrDefault("target_obj"))
            })
            .Where(x => x.Achieve.HasValue && x.Target.HasValue && x.Achieve.Value < x.Target.Value)
            .OrderByDescending(x => x.Date)
            .Select(x => new WorkbookExceptionRow
            {
                Date = x.Date?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
                    ?? x.Row.GetValueOrDefault("report_date", ""),
                Category = string.Join(" · ", new[]
                    {
                        x.Row.GetValueOrDefault("department_group", ""),
                        x.Row.GetValueOrDefault("kpi_category", "")
                    }.Where(v => !string.IsNullOrWhiteSpace(v))),
                Target = FormatPercent(x.Target!.Value),
                Achieved = FormatPercent(x.Achieve!.Value),
                Note = FirstNonEmpty(
                    x.Row.GetValueOrDefault("issue_notes", ""),
                    x.Row.GetValueOrDefault("rootcause_notes", ""))
            })
            .ToList();
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    private static WorkbookCategoryChartViewModel? BuildCyberIncidentChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "cyber_incident");
        if (sheet is null) return null;

        var rowsForFy = ForFiscalYear(sheet, fiscalYear).ToList();
        // Strictly the selected fiscal year. Falling back to every row when
        // the year is empty would quietly show another year's data under
        // this year's heading - and would keep showing figures after the
        // data is cleared. No rows for this year means no chart.
        var basis = rowsForFy;
        var byMonth = GroupByMonth(new WorkbookDatasetSection { Rows = basis, Headers = sheet.Headers }, "date");
        if (byMonth.Count == 0) return null;

        var rates = byMonth.Select(m =>
        {
            var vals = m.Rows.Select(r => ParseDouble(r.GetValueOrDefault("high_critical_actions_closed_on_time_pct")))
                .Where(v => v.HasValue).Select(v => v!.Value * 100).ToList();
            return vals.Count > 0 ? Math.Round(vals.Average(), 1) : 0;
        }).ToList();

        return new WorkbookCategoryChartViewModel
        {
            Title = "Cyber incident: high/critical actions closed on time",
            Description = "cyber_incident, monthly average closed-on-time rate (%) - underlies KPI 1",
            ChartType = "line",
            Labels = byMonth.Select(m => m.MonthLabel).ToList(),
            Series = new() { ["Closed on time %"] = rates }
        };
    }

    private static WorkbookCategoryChartViewModel? BuildDeptObjectiveSecurityChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "objective_breakdown");
        if (sheet is null) return null;

        // Only the security-relevant rows - Vulnerability Patch, Endpoint
        // Protection, Group Scorecard - not IT Infra/System Support/Kaizen,
        // which belong to the other pages this same sheet also feeds.
        var securityCategories = new[] { "Vulnerability Patch Status", "Endpoint Protection", "Security Scorecard" };
        var rows = ForFiscalYear(sheet, fiscalYear)
            .Where(r => securityCategories.Contains(r.GetValueOrDefault("category"), StringComparer.OrdinalIgnoreCase))
            .ToList();
        if (rows.Count == 0) return null;

        var targets = rows.Select(r => Math.Round((ParseDouble(r.GetValueOrDefault("target_value")) ?? 0) * 100, 1)).ToList();
        var primaries = rows.Select(r => Math.Round((ParseDouble(r.GetValueOrDefault("primary_value")) ?? 0) * 100, 1)).ToList();

        return new WorkbookCategoryChartViewModel
        {
            Title = "Security posture vs target",
            Description = "objective_breakdown - Vulnerability Patch, Endpoint Protection, Security Scorecard",
            ChartType = "bar",
            Labels = rows.Select(r => r.GetValueOrDefault("category", "")).ToList(),
            Series = new()
            {
                ["Target %"] = targets,
                ["Actual %"] = primaries
            }
        };
    }

    private static WorkbookCategoryChartViewModel? BuildDrTestChart(IReadOnlyList<WorkbookDatasetSection> datasets)
    {
        var sheet = Find(datasets, "dr_test");
        if (sheet is null || sheet.Rows.Count == 0) return null;

        var byResult = sheet.Rows
            .Select(r => r.GetValueOrDefault("result", "Unknown"))
            .Select(v => string.IsNullOrWhiteSpace(v) ? "Unknown" : v)
            .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Result = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToList();

        return new WorkbookCategoryChartViewModel
        {
            Title = "DR drill results (all-time)",
            Description = "dr_test, drills grouped by outcome - underlies KPI 3",
            ChartType = "doughnut",
            Labels = byResult.Select(x => x.Result).ToList(),
            Series = new() { ["Drills"] = byResult.Select(x => (double)x.Count).ToList() }
        };
    }

    private static WorkbookCategoryChartViewModel? BuildChangeMgmtChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "change_mgmt");
        if (sheet is null) return null;

        var rowsForFy = ForFiscalYear(sheet, fiscalYear).ToList();
        // Strictly the selected fiscal year. Falling back to every row when
        // the year is empty would quietly show another year's data under
        // this year's heading - and would keep showing figures after the
        // data is cleared. No rows for this year means no chart.
        var basis = rowsForFy;
        var byMonth = GroupByMonth(new WorkbookDatasetSection { Rows = basis, Headers = sheet.Headers }, "date");
        if (byMonth.Count == 0) return null;

        var rates = byMonth.Select(m =>
        {
            var vals = m.Rows.Select(r => ParseDouble(r.GetValueOrDefault("success_rate_pct")))
                .Where(v => v.HasValue).Select(v => v!.Value * 100).ToList();
            return vals.Count > 0 ? Math.Round(vals.Average(), 1) : 0;
        }).ToList();

        return new WorkbookCategoryChartViewModel
        {
            Title = "Change request success rate",
            Description = "change_mgmt, monthly success rate (%) - underlies half of KPI 4",
            ChartType = "line",
            Labels = byMonth.Select(m => m.MonthLabel).ToList(),
            Series = new() { ["Success rate %"] = rates }
        };
    }

    private static WorkbookCategoryChartViewModel? BuildGovernanceChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "governance");
        if (sheet is null) return null;

        var rowsForFy = ForFiscalYear(sheet, fiscalYear).ToList();
        // Strictly the selected fiscal year. Falling back to every row when
        // the year is empty would quietly show another year's data under
        // this year's heading - and would keep showing figures after the
        // data is cleared. No rows for this year means no chart.
        var basis = rowsForFy;

        var grouped = basis
            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("category")))
            .Select(r => new
            {
                Label = r.GetValueOrDefault("category", ""),
                Target = ParseDouble(r.GetValueOrDefault("target_value")) ?? 0,
                Actual = ParseDouble(r.GetValueOrDefault("actual_value")) ?? 0
            })
            .ToList();
        if (grouped.Count == 0) return null;

        return new WorkbookCategoryChartViewModel
        {
            Title = "Governance: target vs actual",
            Description = "governance, Audit findings and Training hours - underlies KPI 6 and KPI 11" +
                           $" ({fiscalYear})",
            ChartType = "bar",
            Labels = grouped.Select((x, i) => $"{x.Label} #{i + 1}").ToList(),
            Series = new()
            {
                ["Target"] = grouped.Select(x => Math.Round(x.Target, 1)).ToList(),
                ["Actual"] = grouped.Select(x => Math.Round(x.Actual, 1)).ToList()
            }
        };
    }

    private static WorkbookCategoryChartViewModel? BuildDigitalAdoptionChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "digitaladoption");
        if (sheet is null) return null;

        var rowsForFy = ForFiscalYear(sheet, fiscalYear).ToList();
        // Strictly the selected fiscal year. Falling back to every row when
        // the year is empty would quietly show another year's data under
        // this year's heading - and would keep showing figures after the
        // data is cleared. No rows for this year means no chart.
        var basis = rowsForFy;

        var byMonth = basis
            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("month")))
            .GroupBy(r => r["month"], StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var perUser = g.GroupBy(r => r.GetValueOrDefault("user_id", ""))
                    .Select(u => u.Sum(r => ParseDouble(r.GetValueOrDefault("message_count")) ?? 0))
                    .ToList();
                var rate = perUser.Count > 0 ? perUser.Count(v => v >= 10) * 100.0 / perUser.Count : 0;
                return new { Month = g.Key, Rate = Math.Round(rate, 1) };
            })
            .ToList();
        if (byMonth.Count == 0) return null;

        return new WorkbookCategoryChartViewModel
        {
            Title = "ChatGPT monthly participation",
            Description = "digitaladoption, % of licensed users sending >=10 messages that month - underlies KPI 9",
            ChartType = "bar",
            Labels = byMonth.Select(x => x.Month).ToList(),
            Series = new() { ["Participation %"] = byMonth.Select(x => x.Rate).ToList() }
        };
    }

    private static WorkbookCategoryChartViewModel? BuildOpexMonthlyChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "opex");
        if (sheet is null) return null;

        var rowsForFy = ForFiscalYear(sheet, fiscalYear)
            .Where(r => !r.ContainsKey("controllable") || IsYes(r["controllable"]))
            .ToList();
        // Strictly the selected fiscal year. Falling back to every row when
        // the year is empty would quietly show another year's data under
        // this year's heading - and would keep showing figures after the
        // data is cleared. No rows for this year means no chart.
        var basis = rowsForFy;

        var byMonth = basis
            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("month")))
            .GroupBy(r => r["month"], StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                Month = g.Key,
                Budget = g.Select(r => ParseDouble(r.GetValueOrDefault("budget_rm"))).Where(v => v.HasValue).Sum(v => v!.Value),
                Actual = g.Select(r => ParseDouble(r.GetValueOrDefault("actual_rm"))).Where(v => v.HasValue).Sum(v => v!.Value)
            })
            .ToList();
        if (byMonth.Count == 0) return null;

        return new WorkbookCategoryChartViewModel
        {
            Title = "Controllable MIS OPEX: budget vs actual",
            Description = "opex, monthly controllable spend (RM) - underlies KPI 12" +
                           $" ({fiscalYear})",
            ChartType = "bar",
            Labels = byMonth.Select(x => x.Month).ToList(),
            Series = new()
            {
                ["Budget (RM)"] = byMonth.Select(x => Math.Round(x.Budget, 0)).ToList(),
                ["Actual (RM)"] = byMonth.Select(x => Math.Round(x.Actual, 0)).ToList()
            }
        };
    }

    private static WorkbookCategoryChartViewModel? BuildSafetyAccidentChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "safety");
        if (sheet is null) return null;

        var rowsForFy = ForFiscalYear(sheet, fiscalYear)
            .Where(r => (r.GetValueOrDefault("type") ?? "").Trim().Equals("Accident", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var basis = rowsForFy;   // selected fiscal year only
        if (basis.Count == 0) return null;

        var byMonth = basis
            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("month")))
            .GroupBy(r => r["month"], StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Month = g.Key, Count = g.Sum(r => ParseDouble(r.GetValueOrDefault("count")) ?? 0) })
            .ToList();
        if (byMonth.Count == 0) return null;

        return new WorkbookCategoryChartViewModel
        {
            Title = "Safety accidents by month",
            Description = "safety (Type=Accident), lost-time + recordable injuries - underlies KPI 7",
            ChartType = "bar",
            Labels = byMonth.Select(x => x.Month).ToList(),
            Series = new() { ["Accidents"] = byMonth.Select(x => x.Count).ToList() }
        };
    }

    private static WorkbookCategoryChartViewModel? BuildHiyariHattoChart(
        IReadOnlyList<WorkbookDatasetSection> datasets, string fiscalYear)
    {
        var sheet = Find(datasets, "safety");
        if (sheet is null) return null;

        var rowsForFy = ForFiscalYear(sheet, fiscalYear)
            .Where(r => IsHiyariHatto(r.GetValueOrDefault("type")))
            .ToList();
        var basis = rowsForFy;   // selected fiscal year only
        if (basis.Count == 0) return null;

        var headcount = basis.Select(r => r.GetValueOrDefault("employee", "")).Where(e => !string.IsNullOrWhiteSpace(e)).Distinct().Count();
        if (headcount == 0) return null;

        var byMonth = basis
            .Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault("month")))
            .GroupBy(r => r["month"], StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                Month = g.Key,
                Rate = Math.Round(Math.Min(100.0, g.Sum(r => ParseDouble(r.GetValueOrDefault("count")) ?? 0) * 100.0 / headcount), 1)
            })
            .ToList();
        if (byMonth.Count == 0) return null;

        return new WorkbookCategoryChartViewModel
        {
            Title = "Hiyari-Hatto monthly submission compliance",
            Description = "safety (Type=HiyariHatto), submissions vs headcount per month - underlies KPI 8",
            ChartType = "line",
            Labels = byMonth.Select(x => x.Month).ToList(),
            Series = new() { ["Compliance %"] = byMonth.Select(x => x.Rate).ToList() }
        };
    }

    // ----------------------------------------------------------------
    // Small helpers
    // ----------------------------------------------------------------
    private static WorkbookDatasetSection? Find(IReadOnlyList<WorkbookDatasetSection> datasets, string key)
    {
        // Accept both the legacy literal key style ("Excel_fact_mis_project")
        // and the real sheet name ("fact_mis_project" / "roadmap_digitalization")
        // so existing call sites do not need to change.
        var sheetName = key.StartsWith("Excel_", StringComparison.OrdinalIgnoreCase)
            ? key["Excel_".Length..]
            : key;

        return datasets.FirstOrDefault(x =>
            SheetNameOf(x).Equals(sheetName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Strips the "FY" prefix and any "/" so "FY26/27" and "FY2627" compare equal.</summary>
    private static string NormalizeFy(string? fy) =>
        (fy ?? "").Replace("/", "", StringComparison.Ordinal).Trim().ToUpperInvariant();

    private static IEnumerable<Dictionary<string, string>> ForFiscalYear(
        WorkbookDatasetSection dataset, string fiscalYear)
    {
        var target = NormalizeFy(fiscalYear);
        return dataset.Rows.Where(r => NormalizeFy(r.GetValueOrDefault("fiscal_year")) == target);
    }

    private static List<double> NumericColumn(WorkbookDatasetSection dataset, string column)
    {
        return dataset.Rows
            .Select(r => ParseDouble(r.GetValueOrDefault(column)))
            .Where(v => v.HasValue)
            .Select(v => v!.Value)
            .ToList();
    }

    private static double? ParseDouble(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var cleaned = raw.Trim().TrimEnd('%').Replace(",", "").Replace("RM", "", StringComparison.OrdinalIgnoreCase).Trim();

        return double.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    // ----------------------------------------------------------------
    // Details-modal helpers. Each writes the working out with the real
    // numbers; long lists are shortened only in how many terms they show -
    // the count and the result are always the exact ones used.
    // ----------------------------------------------------------------
    private const int WorkingTerms = 8;

    private const string ReferenceRule = "No target - shown as a reference figure (grey).";

    private const string TextRule =
        "Taken from the status word on the row: Achieved / Complete = green, " +
        "In progress / Pending = amber, Not achieved / Delayed = red.";

    private const string UtilisationRule =
        "Green: spent \u2264 100% of budget\nAmber: up to 5% over budget\nRed: more than 5% over budget";

    private static string Num(double v, string format = "N2") =>
        v.ToString(format, CultureInfo.InvariantCulture);

    private static string DatasetLine(WorkbookDatasetSection? s, int? rowsUsed = null, string? filter = null)
    {
        if (s is null) return "Dataset not imported.";
        var line = $"{SheetNameOf(s)} - {s.RowCount:N0} row(s) imported";
        if (rowsUsed.HasValue && rowsUsed.Value != s.RowCount) line += $", {rowsUsed.Value:N0} used";
        if (!string.IsNullOrWhiteSpace(filter)) line += $" ({filter})";
        return line;
    }

    private static string RowsWorking(int rows) => $"Rows counted = {rows:N0}";

    private static string SumWorking(IReadOnlyList<double> v, string format = "N2")
    {
        if (v.Count == 0) return "No numeric values.";
        var terms = string.Join(" + ", v.Take(WorkingTerms).Select(x => Num(x, format)));
        if (v.Count > WorkingTerms) terms += $" + \u2026 ({v.Count - WorkingTerms:N0} more)";
        return $"\u03a3 = {terms} = {Num(v.Sum(), format)}";
    }

    private static string AverageWorking(IReadOnlyList<double> v, bool percent)
    {
        if (v.Count == 0) return "No numeric values.";
        var fmt = percent ? "N4" : "N2";
        var avg = v.Average();
        var text = $"{SumWorking(v, fmt)}\nn = {v.Count:N0} value(s)\n" +
                   $"Average = {Num(v.Sum(), fmt)} \u00f7 {v.Count:N0} = {Num(avg, fmt)}";
        return percent ? text + $" \u2192 {FormatPercent(avg)}" : text;
    }

    private static string RatioWorking(int part, int whole, string partName, string wholeName)
    {
        if (whole <= 0) return $"{partName} = {part:N0}\n{wholeName} = 0 \u2192 no share can be worked out.";
        return $"{partName} = {part:N0}\n{wholeName} = {whole:N0}\n" +
               $"Share = {part:N0} \u00f7 {whole:N0} = {(double)part / whole:0.####} \u2192 {part * 100.0 / whole:N1}%";
    }

    private static string DistinctWorking(IReadOnlyList<string> values)
    {
        if (values.Count == 0) return "No values found.";
        var shown = string.Join(", ", values.Take(12));
        if (values.Count > 12) shown += $", \u2026 ({values.Count - 12:N0} more)";
        return $"Distinct values: {shown}\nCount = {values.Count:N0}";
    }

    private static string UtilisationWorking(double budgeted, double actual)
    {
        var text = $"Budget = RM {Num(budgeted, "N0")}\nActual = RM {Num(actual, "N0")}";
        return budgeted > 0
            ? text + $"\nUtilisation = {Num(actual, "N0")} \u00f7 {Num(budgeted, "N0")} = {actual / budgeted:P1}"
            : text + "\nNo budget recorded - utilisation cannot be worked out.";
    }

    private static string OpenTicketsWorking(int open, int total)
    {
        var text = $"Open = {open:N0}\nTotal = {total:N0}";
        return total > 0
            ? text + $"\nResolved share = ({total:N0} \u2212 {open:N0}) \u00f7 {total:N0} = {(total - open) * 100.0 / total:N1}%"
            : text;
    }

    private static string FractionRule(double good, double watch) =>
        $"Green: \u2265 {good:0.#%}\nAmber: {watch:0.#%} to < {good:0.#%}\nRed: < {watch:0.#%}";

    /// <summary>
    /// Values like achieve_pct are stored as a fraction (0.9999). Values like
    /// progress_percentage are already stored as a whole percent (1, 50, 100).
    /// alreadyPercent=true skips the *100 conversion for the latter case.
    /// </summary>
    private static string FormatPercent(double value, bool alreadyPercent = false)
    {
        var pct = alreadyPercent ? value : value * 100;
        return pct.ToString("N1", CultureInfo.InvariantCulture) + "%";
    }
}
