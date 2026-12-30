using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.KPI;

public class MisTargetEntity
{
    [Key]
    public int Id { get; set; }
    public double? Target { get; set; }
    public string FY { get; set; } = "";
    public double? TargetValue { get; set; }
}
