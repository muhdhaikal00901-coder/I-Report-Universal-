using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.KPI;

/// <summary>
/// The master KPI catalog (workbook sheet: dim_kpi_master).
/// One row per KPI in the KPI framework.
/// </summary>
public class KpiMasterEntity
{
    [Key]
    public int Id { get; set; }

    public int KpiId { get; set; }
    public string FiscalYear { get; set; } = "";
    public string MainTask { get; set; } = "";
    public string FocusArea { get; set; } = "";
    public string ActionPlan { get; set; } = "";
    public string KpiNameDetailed { get; set; } = "";
    public string TargetDetailed { get; set; } = "";
    public string KpiName { get; set; } = "";
    public string Target { get; set; } = "";
    public double? WeightagePct { get; set; }
    public string CriticalityPriority { get; set; } = "";
    public string CriticalityGroup { get; set; } = "";
    public string ReasonForWeightage { get; set; } = "";
}
