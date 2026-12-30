using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisSecurityEntity
{
    [Key]
    public int Id { get; set; }
    public int No { get; set; }
    public string FY { get; set; } = "";
    public string Group { get; set; } = "";
    public string Description { get; set; } = "";
    public string Remark { get; set; } = "";
    public string Note { get; set; } = "";
    public string Date { get; set; } = "";
    public double? Target { get; set; }
    public double? MonthlyAchievement { get; set; }
}
