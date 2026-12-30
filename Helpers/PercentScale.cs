namespace MIS.KPI.Helpers;

/// <summary>
/// Workbooks write percentages two ways: as plain numbers (97 for 97%) or as
/// Excel percent cells, which arrive as fractions (0.97). The calculations all
/// work in fractions, so a column is converted before it is used.
///
/// Decided per column, not per cell: one value above 2 means the column holds
/// plain numbers, so a 1 or 0.5 beside it is 1% or 0.5%.
/// </summary>
public static class PercentScale
{
    public static double Divisor(IEnumerable<double?> values) =>
        values.Any(v => v is > 2) ? 100.0 : 1.0;
}

/// <summary>Status words, matched the way people type them in a workbook.</summary>
public static class StatusWords
{
    /// <summary>"Complete", "Completed", "COMPLETED".</summary>
    public static bool IsComplete(string? status) =>
        (status ?? "").Trim().StartsWith("Complet", StringComparison.OrdinalIgnoreCase);

    /// <summary>"WIP", "In Progress", "Ongoing".</summary>
    public static bool IsInProgress(string? status)
    {
        var text = (status ?? "").Trim();
        return text.Equals("WIP", StringComparison.OrdinalIgnoreCase)
            || text.Equals("In Progress", StringComparison.OrdinalIgnoreCase)
            || text.Equals("Ongoing", StringComparison.OrdinalIgnoreCase);
    }
}
