using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisGovernanceEntity
{
    [Key]
    public int Id { get; set; }
    public string FY { get; set; } = "";
    public string Category { get; set; } = "";
    public string Owner { get; set; } = "";
    public double? TargetValue { get; set; }
    public double? ActualValue { get; set; }
    public string Status { get; set; } = "";
}
