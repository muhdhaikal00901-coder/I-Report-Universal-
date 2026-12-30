using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.KPI;

/// <summary>
/// A scored snapshot of a KPI at a point in time (workbook sheet:
/// fact_kpi_score_snapshot). Links to KpiMasterEntity via KpiId.
/// </summary>
public class KpiScoreSnapshotEntity
{
    [Key]
    public int Id { get; set; }

    public int KpiId { get; set; }
    public string SnapshotLabel { get; set; } = "";
    public double? Mark { get; set; }
    public double? WeightagePct { get; set; }
    public double? TotalScore { get; set; }
}
