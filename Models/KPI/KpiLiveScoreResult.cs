namespace MIS.KPI.Models.KPI;

/// <summary>
/// The result of attempting to compute one KPI's Mark live from whatever
/// real operational data currently exists in the database (see
/// LiveKpiScoringService). This is deliberately honest about the two ways
/// a computation can turn out:
///   - IsLive = true  -> a real, data-backed Mark was computed. Basis says
///                       exactly which table/rows/formula produced it.
///   - IsLive = false -> no operational data exists yet to compute this KPI
///                       (not "the data says zero" - genuinely nothing to
///                       compute from). Basis explains what's missing.
/// Callers should NOT invent a Mark when IsLive is false; fall back to the
/// last known fact_kpi_score_snapshot value instead (see
/// MisDashboardService.GetKpiCatalogAsync).
/// </summary>
public sealed class KpiLiveScoreResult
{
    public int KpiId { get; set; }
    public bool IsLive { get; set; }
    public double? ActualValue { get; set; }
    public string ActualDisplay { get; set; } = "";
    public double? Mark { get; set; }
    public string Basis { get; set; } = "";
}
