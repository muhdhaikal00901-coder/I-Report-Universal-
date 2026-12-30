using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisOpexEntity
{
    [Key]
    public int Id { get; set; }
    public string FY { get; set; } = "";
    public string Month { get; set; } = "";
    public string CostCategory { get; set; } = "";
    public double? BudgetRM { get; set; }
    public double? ActualRM { get; set; }
    public bool Controllable { get; set; }
}
