using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisMonthlyEntity
{
    [Key]
    public int Id { get; set; }
    public int Title { get; set; }
    public string Group { get; set; } = "";
    public string Category { get; set; } = "";
    public string FY { get; set; } = "";
    public string Date { get; set; } = "";
    public string Column1 { get; set; } = "";
    public string Issue { get; set; } = "";
    public double? TargetObj { get; set; }
    public double? NotAchieve { get; set; }
    public double? Achieve { get; set; }
    public double? TotalItemMonthly { get; set; }
    public double? AccumulativeMISMonthly { get; set; }
    public string Column2 { get; set; } = "";
    public string Rootcause { get; set; } = "";
    public string Impact { get; set; } = "";
    public string Solution { get; set; } = "";
}
