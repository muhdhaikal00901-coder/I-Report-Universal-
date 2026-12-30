using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.KPI;

public class MisKpiWeightEntity
{
    [Key]
    public int Id { get; set; }
    public string FY { get; set; } = "";
    public string Month { get; set; } = "";
    public string KpiName { get; set; } = "";
    public double Weight { get; set; }
    public double? RawResult { get; set; }
    public int? Score { get; set; }
    public bool HasMajorIncident { get; set; }
    public bool RecoveredLate { get; set; }
    public string Evidence { get; set; } = "";
}
