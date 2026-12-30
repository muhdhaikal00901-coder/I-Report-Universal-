using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisProjectEntity
{
    [Key]
    public int Id { get; set; }
    public int No { get; set; }
    public string FY { get; set; } = "";
    public string Group { get; set; } = "";
    public string Budgetted { get; set; } = "";
    public string Period { get; set; } = "";
    public string Project { get; set; } = "";
    public string DateStart { get; set; } = "";
    public string DateEnd { get; set; } = "";
    public string INT { get; set; } = "";
    public string EXT { get; set; } = "";
    public string CostSaving { get; set; } = "";
    public string Kaizen { get; set; } = "";
    public double? PlanPercentage { get; set; }
    public double? Progress { get; set; }
    public string Status { get; set; } = "";
    public string ProgressNote { get; set; } = "";
    public string Currency { get; set; } = "";
    public double? Cost { get; set; }
    public string Pic { get; set; } = "";
    public string Priority { get; set; } = "";
}
