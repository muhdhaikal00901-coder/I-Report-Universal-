using System.Text.RegularExpressions;

namespace MIS.KPI.Models.Dashboard;

/// <summary>
/// One dashboard stat card, rendered by Pages/Shared/_StatCard.cshtml.
///
/// This exists because the identical card block was pasted into five
/// dashboard views (ItPerformance, ItProject, Cybersecurity, Sustainable,
/// Safety). Each copy had its own mark-to-colour ternary for KPI cards and
/// its own kd-tint-a..d rotation for metric cards, which meant a metric card
/// was coloured by its POSITION in the list rather than by how it is doing.
/// One partial, one status source, and a card that is red is red because of
/// its own figure.
/// </summary>
public sealed class StatCardViewModel
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";

    /// <summary>Small suffix next to the figure, e.g. "/5" on a KPI mark.</summary>
    public string Unit { get; set; } = "";

    /// <summary>Uses the smaller figure size (long text values, money).</summary>
    public bool SmallValue { get; set; }

    public List<string> Footnotes { get; set; } = new();

    /// <summary>Shows the LIVE pill, appended to the last footnote line.</summary>
    public bool IsLive { get; set; }

    public CardStatus Status { get; set; } = CardStatus.Unknown;

    /// <summary>
    /// The value this card filters the page by when clicked, emitted as
    /// data-xf-value for cross-filter.js.
    ///
    /// A chart slice carries its own label, but a card's caption is written
    /// for a reader ("Average KPI achievement") and rarely matches a cell in
    /// any table. Declaring the value explicitly is what makes a card filter
    /// to something real instead of silently matching nothing. Cards that
    /// leave it null fall back to their caption text.
    /// </summary>
    public string? FilterValue { get; set; }

    // ------------------------------------------------------------------
    // Optional data-kpi-* payload, carried by the KPI cards on
    // ItPerformance. These are nullable on purpose: Razor drops an
    // attribute entirely when its value expression is null, so a metric
    // card renders without them rather than with a row of empty ones.
    // ------------------------------------------------------------------
    public string? KpiId { get; set; }
    public string? KpiBasis { get; set; }
    public string? KpiFocus { get; set; }
    public string? KpiTarget { get; set; }
    public string? KpiPriority { get; set; }
    public string? KpiWeight { get; set; }
    public string? KpiLive { get; set; }

    // ------------------------------------------------------------------
    // Details modal payload (data-tile-* on the card).
    //
    // The same four attributes the Main dashboard's tiles already carry,
    // so one modal in site.js - and the report editor's "Where this number
    // comes from" panel - read every card in the product the same way:
    //   Source  - the dataset and rows the figure was computed from
    //   Formula - how it is computed, in words
    //   Calc    - the arithmetic with this page's actual numbers
    //   Rule    - what decides the card's colour
    // All nullable: Razor drops a null attribute, so a card that has
    // nothing to declare simply carries none.
    // ------------------------------------------------------------------
    public string? Source { get; set; }
    public string? Formula { get; set; }
    public string? Calc { get; set; }
    public string? Rule { get; set; }

    public string ToneClass => Status.StatClass();
    public string StatusText => Status.Text();
    public string StatusKey => Status.Key();

    /// <summary>
    /// A stable element id. report-editor.js pins a saved layout edit to an
    /// explicit id and only falls back to a body-relative tag+index path when
    /// there isn't one - and that path shifts whenever anything earlier on the
    /// page appears or disappears (the post-login "Welcome back" banner, for
    /// one). Every card gets a real id for that reason.
    /// </summary>
    public static string Slug(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "card";

        var slug = Regex.Replace(text.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "card" : slug;
    }

    /// <summary>
    /// A KPI from the KPI scorecard. Coloured by its 1-5 mark,
    /// which is the only thing that KPI is actually measured on.
    /// </summary>
    public static StatCardViewModel FromKpi(KpiCatalogItem kpi, bool includeKpiDataAttributes = false)
    {
        var card = new StatCardViewModel
        {
            Id = $"kpi-stat-{kpi.KpiId}",
            Label = kpi.KpiName,
            Value = kpi.LatestMark?.ToString("0") ?? "",
            Unit = kpi.LatestMark.HasValue ? "/5" : "",
            Status = CardStatusEvaluator.FromMark(kpi.LatestMark),
            IsLive = kpi.IsLive,
            FilterValue = kpi.KpiName
        };

        if (!string.IsNullOrWhiteSpace(kpi.ActualDisplay))
        {
            card.Footnotes.Add(kpi.ActualDisplay);
        }

        card.Footnotes.Add($"{(kpi.WeightagePct ?? 0):0%} weight");

        // Details for the modal. Always set - unlike the data-kpi-* payload
        // below, which only ItPerformance asks for - because every KPI card
        // should be able to say where its mark came from.
        var weight = kpi.WeightagePct ?? 0;
        card.Source = string.IsNullOrWhiteSpace(kpi.Basis)
            ? "KPI " + kpi.KpiId + " - no source recorded."
            : "KPI " + kpi.KpiId + " (" + kpi.FocusArea + "). " + kpi.Basis;
        card.Formula = KpiMarkScale.Describe(kpi.KpiId)
            + "\nWeighted score = Mark \u00d7 Weightage";
        card.Calc = BuildKpiWorking(kpi, weight);
        card.Rule = "Green: mark 3 to 5\nAmber: mark 2\nRed: mark 1\nGrey: not scored yet";

        if (includeKpiDataAttributes)
        {
            card.KpiId = kpi.KpiId.ToString();
            card.KpiBasis = kpi.Basis ?? "";
            card.KpiFocus = kpi.FocusArea ?? "";
            card.KpiTarget = kpi.Target ?? "";
            card.KpiPriority = kpi.CriticalityPriority ?? "";
            card.KpiWeight = $"{(kpi.WeightagePct ?? 0):0.#%}";
            card.KpiLive = kpi.IsLive.ToString().ToLowerInvariant();
        }

        return card;
    }

    /// <summary>
    /// A supporting workbook metric. Uses the status the service computed
    /// when it had the numbers to hand, and otherwise lets the card work it
    /// out from its own caption, figure and note (see WorkbookDataMetric.Tone).
    /// </summary>
    public static StatCardViewModel FromMetric(WorkbookDataMetric metric)
    {
        var card = new StatCardViewModel
        {
            Id = "metric-tile-" + Slug(metric.Label),
            Label = metric.Label,
            Value = metric.Value,
            SmallValue = true,
            Status = metric.Tone,
            FilterValue = metric.Label
        };

        if (!string.IsNullOrWhiteSpace(metric.Detail))
        {
            card.Footnotes.Add(metric.Detail);
        }

        // Details for the modal, as WorkbookDataPageService computed them.
        card.Source = NullIfBlank(metric.Dataset);
        card.Formula = NullIfBlank(metric.Formula);
        card.Calc = NullIfBlank(metric.Working);
        card.Rule = NullIfBlank(metric.Rule);

        return card;
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>
    /// The arithmetic behind a KPI card, written with today's numbers:
    /// the measured figure, the band it falls in, and the weighted score
    /// MisDashboardService computes from it (mark x weightage).
    /// </summary>
    private static string BuildKpiWorking(KpiCatalogItem kpi, double weight)
    {
        var lines = new List<string>();

        lines.Add("Measured: " + (string.IsNullOrWhiteSpace(kpi.ActualDisplay) ? "no live figure" : kpi.ActualDisplay));
        if (!string.IsNullOrWhiteSpace(kpi.Target)) lines.Add("Target: " + kpi.Target);

        if (kpi.LatestMark.HasValue)
        {
            var mark = kpi.LatestMark.Value;
            var total = kpi.LatestTotalScore ?? mark * weight;
            lines.Add("Band on the scale above \u2192 Mark " + mark.ToString("0.#") + " / 5");
            lines.Add("Weighted score = " + mark.ToString("0.#") + " \u00d7 " + weight.ToString("0.#%")
                + " = " + total.ToString("0.00"));
            lines.Add(kpi.IsLive
                ? "Recalculated from imported data on this page load."
                : "Taken from the last recorded snapshot (no live data).");
        }
        else
        {
            lines.Add("No mark yet - " + (string.IsNullOrWhiteSpace(kpi.Basis) ? "nothing to score." : kpi.Basis));
        }

        return string.Join("\n", lines);
    }
}

/// <summary>
/// The 1-5 marking bands for the twelve KPIs, written out for the details
/// modal.
///
/// These MIRROR the thresholds coded in Services/Kpi/LiveKpiScoringService
/// (one Compute method per KPI). That service is the authority - if a band
/// changes there, change the matching line here, or the modal will explain
/// a rule the score no longer follows.
/// </summary>
public static class KpiMarkScale
{
    private static readonly Dictionary<int, string> Bands = new()
    {
        [1] = "Major cyber incidents in the year, then high/critical actions closed on time:\n"
            + "5 = 0 incidents and \u2265 98% closed on time\n4 = 0 incidents and \u2265 95%\n"
            + "3 = 0 incidents, below 95%\n2 = 1 incident\n1 = 2 or more incidents",
        [2] = "Average uptime = \u03a3 Achieve \u00f7 number of MIS_Monthly records:\n"
            + "5 = \u2265 99%\n4 = 98% to < 99%\n3 = 97% to < 98%\n2 = 95% to < 97%\n1 = < 95%",
        [3] = "DR drill pass rate = drills passed \u00f7 drills run (at least 3 drills needed):\n"
            + "5 = 100% and average recovery \u2264 85% of the RTO target\n4 = 100%\n"
            + "3 = 80% to < 100%\n2 = 50% to < 80%\n1 = < 50%",
        [4] = "Combined rate = average of (helpdesk tickets resolved \u00f7 tickets) and "
            + "(successful changes \u00f7 change requests):\n"
            + "5 = \u2265 99.5%\n4 = 98.5% to < 99.5%\n3 = 97% to < 98.5%\n2 = 94% to < 97%\n1 = < 94%",
        [5] = "Roadmap milestone delivered by its due date:\n5 = on time\n1 = late",
        [6] = "Major non-conformance findings in the year:\n5 = 0\n2 = 1\n1 = 2 or more",
        [7] = "Safety accidents in the year:\n5 = 0\n1 = 1 or more",
        [8] = "Compliance = average over months of min(1, submissions \u00f7 headcount):\n"
            + "4 = 100%\n3 = 95% to < 100%\n2 = 70% to < 95%\n1 = < 70%\n(5 needs documented evidence and is not awarded automatically)",
        [9] = "Participation = average over months of (users sending \u2265 10 messages \u00f7 users that month):\n"
            + "4 = 100%\n3 = 95% to < 100%\n2 = 70% to < 95%\n1 = < 70%\n(5 needs documented evidence and is not awarded automatically)",
        [10] = "Completed kaizen vs pro-rated target (annual target \u00d7 months elapsed \u00f7 12):\n"
            + "5 = \u2265 150% of target\n4 = 120% to < 150%\n3 = 100% to < 120%\n2 = 70% to < 100%\n1 = < 70%",
        [11] = "Average Actual \u00f7 Target training hours, annualised (\u00d7 12 \u00f7 months elapsed):\n"
            + "5 = \u2265 1.5\n4 = 1.2 to < 1.5\n3 = 1.0 to < 1.2\n2 = 0.7 to < 1.0\n1 = < 0.7",
        [12] = "Saving = (Budget \u2212 Actual) \u00f7 Budget on controllable OPEX:\n"
            + "5 = \u2265 10%\n4 = 7% to < 10%\n3 = 5% to < 7%\n2 = 0% to < 5%\n1 = overspent (< 0%)",
    };

    public static string Describe(int kpiId) =>
        Bands.TryGetValue(kpiId, out var text)
            ? "Mark (1-5) - " + text
            : "Mark (1-5) from the workbook's scoring scale.";
}
