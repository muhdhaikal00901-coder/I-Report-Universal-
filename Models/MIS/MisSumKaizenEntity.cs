using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisSumKaizenEntity
{
    [Key]
    public int Id { get; set; }
    public int No { get; set; }
    public string FY { get; set; } = "";
    public string Status { get; set; } = "";
    public double? Plan { get; set; }
    public double? Actual { get; set; }
    public double? Percentage { get; set; }
}
