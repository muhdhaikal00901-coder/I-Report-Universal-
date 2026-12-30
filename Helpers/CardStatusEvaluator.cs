using System.Globalization;
using System.Text.RegularExpressions;

namespace MIS.KPI.Helpers;

/// <summary>
/// The health of a single card. Three live states plus one honest
/// "nothing to judge against" state.
///
/// Unknown is deliberate and is NOT a fourth colour for the sake of it.
/// A raw inventory count ("Department groups: 5", "KPI definitions: 20")
/// has no target, no direction and no deadline - painting it green would
/// claim an achievement that was never measured, and painting it red would
/// raise an alarm about nothing. Those cards stay slate and say "Reference",
/// which is the truthful answer. Everything that CAN be judged is judged.
/// </summary>
public enum CardStatus
{
    /// <summary>No target, no direction - a reference figure only.</summary>
    Unknown = 0,

    /// <summary>At or above target / achieved / complete.</summary>
    Good = 1,

    /// <summary>In progress, pending, partially there, or inside the watch band.</summary>
    Watch = 2,

    /// <summary>Below target, behind, delayed, breached or critical.</summary>
    Bad = 3
}

/// <summary>
/// One place where every dashboard card works out whether it is green,
/// amber, red or unjudgeable. Before this existed each page repeated its
/// own ternary (Main.cshtml had Band(), the five workbook pages each had a
/// mark >= 4 ? ... chain, and the metric cards had no status at all - they
/// cycled through kd-tint-a..d, which is decoration, not meaning).
///
/// Two ways in:
///   * Explicit  - the caller already computed the numbers, so it calls
///                 FromRatio / FromPercent / FromMark / FromText directly.
///                 Always preferred: it cannot be wrong.
///   * Inferred  - Infer(label, value, detail) reads the card's own text
///                 and works the status out. This is what makes a card
///                 that nobody has wired up still assess itself, including
///                 any metric added to the service later.
/// </summary>
public static class CardStatusEvaluator
{
    // ------------------------------------------------------------------
    // Rendering - each markup family keeps its existing look, so nothing
    // about the visual design changes, only which class a card resolves to.
    // ------------------------------------------------------------------

    // Four tones, matching the four states this enum actually has.
    //
    // Unknown used to fall through to RED along with Bad. That made an empty
    // database look like a catastrophe - every tile scarlet at once, reading
    // as "everything is failing" when what happened was "nothing has been
    // imported" - and it made a plain inventory count ("KPI definitions: 20")
    // look like an alarm. Slate is the truthful answer for a figure with no
    // target, no direction and no deadline, which is exactly what the enum
    // above says it is for. Everything that CAN be judged is still judged.
    /// <summary>Class for .kd-stat cards (the five workbook dashboards).</summary>
    public static string StatClass(this CardStatus status) => status switch
    {
        CardStatus.Good => "kd-stat-good",
        CardStatus.Watch => "kd-stat-warn",
        CardStatus.Bad => "kd-stat-bad",
        _ => "kd-stat-ref"
    };

    /// <summary>Class for .pb-TILE tiles (the Main dashboard strip).</summary>
    public static string TileClass(this CardStatus status) => status switch
    {
        CardStatus.Good => "st-green",
        CardStatus.Watch => "st-amber",
        CardStatus.Bad => "st-red",
        _ => "st-slate"
    };

    /// <summary>Tailwind background for the inline mark badge in tables.</summary>
    public static string BadgeClass(this CardStatus status) => status switch
    {
        CardStatus.Good => "bg-emerald-600",
        CardStatus.Watch => "bg-amber-500",
        CardStatus.Bad => "bg-rose-600",
        _ => "bg-slate-500"
    };

    /// <summary>
    /// Short word shown on the card itself, so the verdict survives a
    /// greyscale printout, a projector with bad colour, and colour-blind
    /// readers. "Reference" is the word the enum above promises for a figure
    /// with nothing to be judged against.
    /// </summary>
    public static string Text(this CardStatus status) => status switch
    {
        CardStatus.Good => "On target",
        CardStatus.Watch => "In progress",
        CardStatus.Bad => "Needs attention",
        _ => "Reference"
    };

    /// <summary>Stable machine-readable value, emitted as data-card-status.</summary>
    public static string Key(this CardStatus status) => status switch
    {
        CardStatus.Good => "good",
        CardStatus.Watch => "watch",
        CardStatus.Bad => "bad",
        _ => "none"
    };

    // ------------------------------------------------------------------
    // Explicit evaluation
    // ------------------------------------------------------------------

    /// <summary>
    /// An achieved/total pair. Anything at or past the target fraction is
    /// green; anything still meaningfully under way is amber; a stalled or
    /// near-empty ratio is red. An empty denominator is unjudgeable, not
    /// zero percent - "0 of 0 projects complete" is not a failure.
    /// </summary>
    public static CardStatus FromRatio(double achieved, double total, double good = 0.9, double watch = 0.5)
    {
        if (total <= 0) return CardStatus.Unknown;
        return FromFraction(achieved / total, good, watch);
    }

    /// <summary>A 0-1 fraction against two thresholds.</summary>
    public static CardStatus FromFraction(double fraction, double good = 0.9, double watch = 0.5) =>
        fraction >= good ? CardStatus.Good
        : fraction >= watch ? CardStatus.Watch
        : CardStatus.Bad;

    /// <summary>A 0-100 percentage against two thresholds.</summary>
    public static CardStatus FromPercent(double pct, double good = 90, double watch = 75) =>
        pct >= good ? CardStatus.Good
        : pct >= watch ? CardStatus.Watch
        : CardStatus.Bad;

    /// <summary>
    /// A measured value against its own target. watchBand is how far short
    /// a value may fall and still count as "on its way" rather than behind -
    /// 10% of the target by default.
    /// </summary>
    public static CardStatus FromTarget(double actual, double target, bool higherIsBetter = true, double watchBand = 0.10)
    {
        if (target == 0) return CardStatus.Unknown;

        var slack = Math.Abs(target) * watchBand;

        if (higherIsBetter)
        {
            if (actual >= target) return CardStatus.Good;
            return actual >= target - slack ? CardStatus.Watch : CardStatus.Bad;
        }

        if (actual <= target) return CardStatus.Good;
        return actual <= target + slack ? CardStatus.Watch : CardStatus.Bad;
    }

    /// <summary>
    /// Budget utilisation. At or under budget is green, a modest overrun is
    /// amber, a real overrun is red. Nothing budgeted is unjudgeable.
    /// </summary>
    public static CardStatus FromUtilisation(double actual, double budget, double overrunTolerance = 0.05)
    {
        if (budget <= 0) return CardStatus.Unknown;

        var ratio = actual / budget;
        if (ratio <= 1) return CardStatus.Good;
        return ratio <= 1 + overrunTolerance ? CardStatus.Watch : CardStatus.Bad;
    }

    /// <summary>
    /// A 1-5 KPI mark: 5 is best, 3 means the target is met, 1 is worst.
    /// So the green line sits at 3, not 4.
    /// Compared with >= so a mark of 3.5 is handled too.
    /// </summary>
    public static CardStatus FromMark(double? mark)
    {
        if (!mark.HasValue) return CardStatus.Unknown;
        if (mark.Value >= 3) return CardStatus.Good;
        return mark.Value >= 2 ? CardStatus.Watch : CardStatus.Bad;
    }

    /// <summary>
    /// A written status straight out of the workbook - "Achieved",
    /// "In Progress", "Delayed", "Pending", "Not Achieved" and so on.
    ///
    /// Negatives are matched FIRST on purpose: "Not Achieved" contains
    /// "Achieved", and "Incomplete" contains "Complete", so a good-first
    /// scan turns every miss green.
    /// </summary>
    public static CardStatus FromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return CardStatus.Unknown;

        var t = " " + Regex.Replace(text.ToLowerInvariant(), @"[_\-]+", " ") + " ";
        t = Regex.Replace(t, @"\s+", " ");

        foreach (var w in BadWords)
        {
            if (t.Contains(w, StringComparison.Ordinal)) return CardStatus.Bad;
        }

        foreach (var w in WatchWords)
        {
            if (t.Contains(w, StringComparison.Ordinal)) return CardStatus.Watch;
        }

        foreach (var w in GoodWords)
        {
            if (t.Contains(w, StringComparison.Ordinal)) return CardStatus.Good;
        }

        return CardStatus.Unknown;
    }

    // ------------------------------------------------------------------
    // Inference - a card reads its own caption, figure and note
    // ------------------------------------------------------------------

    /// <summary>
    /// Works out a card's status from nothing but the text it already
    /// displays. Order matters: a written verdict beats a number, a ratio
    /// beats a bare figure, and a target quoted in the note beats the
    /// default thresholds.
    /// </summary>
    public static CardStatus Infer(string? label, string? value, string? detail = null)
    {
        var lbl = label ?? "";
        var val = (value ?? "").Trim();
        var det = detail ?? "";

        // An em dash, "-" or "--" is the page's own "no data yet".
        if (val.Length == 0 || val is "-" or "--" or "\u2014" or "N/A" or "n/a")
        {
            return CardStatus.Unknown;
        }

        // 1. The figure IS a verdict ("Achieved", "In Progress", "Delayed").
        if (!HasDigit(val))
        {
            var spoken = FromText(val);
            if (spoken != CardStatus.Unknown) return spoken;
        }

        var lowerIsBetter = LowerIsBetter(lbl);

        // 2. "8 / 12" - achieved out of total.
        var ratio = TryRatio(val);
        if (ratio.HasValue)
        {
            return lowerIsBetter
                ? FromFraction(1 - ratio.Value)
                : FromFraction(ratio.Value);
        }

        // 3. A percentage, ideally against a target quoted in the note.
        var pct = TryPercent(val);
        if (pct.HasValue)
        {
            var target = TryTargetPercent(det) ?? TryTargetPercent(lbl);
            if (target.HasValue) return FromTarget(pct.Value, target.Value, !lowerIsBetter);

            // "OPEX utilization: 118%" is a budget overrun, not a result 18%
            // past target. Read against 100 in the inverted direction, or a
            // page would cheerfully paint an overspend green.
            if (IsUtilisation(lbl)) return FromUtilisation(pct.Value, 100);

            return lowerIsBetter
                ? FromTarget(pct.Value, 5, higherIsBetter: false, watchBand: 1)
                : FromPercent(pct.Value);
        }

        // 4. A money figure with its actual spend in the note - utilisation.
        var budget = TryNumber(val);
        if (budget.HasValue && IsBudget(lbl))
        {
            var actual = TryActualSpend(det);
            if (actual.HasValue) return FromUtilisation(actual.Value, budget.Value);
        }

        // 5. A bare count. Only judgeable when the caption names something
        //    you want less of - open tickets, delays, incidents, breaches.
        //    Everything else is a reference figure and says so.
        if (budget.HasValue && lowerIsBetter)
        {
            if (budget.Value <= 0) return CardStatus.Good;
            return Severe(lbl) ? CardStatus.Bad : CardStatus.Watch;
        }

        // 6. Last resort - a verdict hiding in the note ("Status: Delayed - ...").
        return FromText(det);
    }

    // ------------------------------------------------------------------
    // Vocabulary
    // ------------------------------------------------------------------

    // Checked before the good list - see FromText.
    private static readonly string[] BadWords =
    {
        " not achieved", " not achieve", " unachieved", " not met", " not complete",
        " incomplete", " not started", " not on track", " off track", " behind",
        // Note there is no bare " miss " here: it matches "near-miss", and a
        // near-miss report is a safety process working, not a failure.
        " below target", " under target", " missed", " fail", " failed",
        " failure", " delayed", " delay ", " overdue", " late ", " lapsed",
        " breach", " breached", " critical", " severe", " major incident",
        " escalated", " unresolved", " rejected", " cancelled", " canceled",
        " non compliant", " noncompliant", " non conformance", " nonconformance",
        " over budget", " overrun", " exceeded budget", " red ", " stopped", " blocked"
    };

    private static readonly string[] WatchWords =
    {
        " in progress", " inprogress", " progressing", " ongoing", " on going",
        " wip", " work in progress", " pending", " partial", " partially",
        " to be planned", " tbp", " planned", " scheduled", " monitoring",
        " monitor", " under review", " in review", " reviewing", " draft",
        " on hold", " awaiting", " at risk", " near target", " amber", " yellow",
        " open ", " outstanding", " carried forward", " deferred"
    };

    private static readonly string[] GoodWords =
    {
        " achieved", " achieve", " met ", " meets", " meeting target",
        " on target", " above target", " exceeded target", " exceeds",
        " on track", " ontrack", " complete", " completed", " done",
        " closed", " resolved", " filled", " pass", " passed", " compliant",
        " within budget", " under budget", " healthy", " satisfactory",
        " green", " no issue", " no incident", " nil"
    };

    // Captions where a bigger number is a worse result.
    private static readonly string[] LowerIsBetterWords =
    {
        "open", "outstanding", "backlog", "pending", "unresolved", "overdue",
        "delayed", "delay", "late", "incident", "threat", "breach", "attack",
        // Deliberately NOT "near miss" / "hiyari": in Hiyari-Hatto a HIGHER
        // report count is the healthy signal, so treating it as something to
        // minimise would punish the department for reporting properly.
        "vulnerability", "accident", "injury",
        "non conformance", "nonconformance", "ncr", "defect", "downtime",
        "outage", "failure", "error", "issue", "risk", "gap", "shortfall",
        "variance", "overrun", "rejected", "complaint", "escalation"
    };

    // Of those, the ones where even one occurrence is a red, not an amber.
    private static readonly string[] SevereWords =
    {
        "breach", "major", "critical", "accident", "injury", "fatal",
        "overdue", "delayed", "delay", "non conformance", "nonconformance",
        "ncr", "outage", "unresolved", "escalation", "attack"
    };

    private static bool LowerIsBetter(string label) => ContainsAny(label, LowerIsBetterWords);

    private static bool Severe(string label) => ContainsAny(label, SevereWords);

    private static bool IsBudget(string label) =>
        ContainsAny(label, new[] { "budget", "opex", "capex", "spend", "cost", "amp " });

    /// <summary>A percentage where 100% is the ceiling, not the goal.</summary>
    private static bool IsUtilisation(string label) =>
        ContainsAny(label, new[] { "utilization", "utilisation", "utilized", "utilised", "consumed", "burn" });

    private static bool ContainsAny(string text, IEnumerable<string> needles)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        var t = Regex.Replace(text.ToLowerInvariant(), @"[_\-]+", " ");
        t = Regex.Replace(t, @"\s+", " ");

        return needles.Any(n => t.Contains(n, StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------
    // Parsing
    // ------------------------------------------------------------------

    private static bool HasDigit(string s) => s.Any(char.IsDigit);

    /// <summary>"8 / 12" or "8/12" as a 0-1 fraction. Also catches "4 / 5" marks.</summary>
    private static double? TryRatio(string value)
    {
        var m = Regex.Match(value, @"^\s*([\d.,]+)\s*/\s*([\d.,]+)\s*$");
        if (!m.Success) return null;

        var a = TryNumber(m.Groups[1].Value);
        var b = TryNumber(m.Groups[2].Value);

        if (a is null || b is null || b.Value <= 0) return null;
        return a.Value / b.Value;
    }

    /// <summary>"95.5%" as 95.5.</summary>
    private static double? TryPercent(string value)
    {
        var m = Regex.Match(value, @"(-?[\d.,]+)\s*%");
        return m.Success ? TryNumber(m.Groups[1].Value) : null;
    }

    /// <summary>"Target 97%", "target: 97 %", "vs target 97%".</summary>
    private static double? TryTargetPercent(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var m = Regex.Match(text, @"target[^\d%\-]{0,12}(-?[\d.,]+)\s*%", RegexOptions.IgnoreCase);
        return m.Success ? TryNumber(m.Groups[1].Value) : null;
    }

    /// <summary>"RM 10,000 actual spend" -> 10000.</summary>
    private static double? TryActualSpend(string detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return null;

        var m = Regex.Match(detail, @"(?:RM\s*)?(-?[\d.,]+)\s*(?:actual|spent|spend)", RegexOptions.IgnoreCase);
        if (m.Success) return TryNumber(m.Groups[1].Value);

        m = Regex.Match(detail, @"(?:actual|spent|spend)[^\d\-]{0,12}(-?[\d.,]+)", RegexOptions.IgnoreCase);
        return m.Success ? TryNumber(m.Groups[1].Value) : null;
    }

    /// <summary>Strips RM, commas, % and spaces off a figure.</summary>
    private static double? TryNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var cleaned = Regex.Replace(value, @"(?i)\brm\b", "");
        cleaned = cleaned.Replace(",", "").Replace("%", "").Replace(" ", "").Trim();

        return double.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }
}
