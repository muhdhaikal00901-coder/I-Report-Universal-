using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisStageGateEntity
{
    [Key]
    public int Id { get; set; }
    public string FY { get; set; } = "";
    public string Gate { get; set; } = "";
    public string Status { get; set; } = "";
    public string DecisionDate { get; set; } = "";
    public string Decision { get; set; } = "";
    public string Approver { get; set; } = "";
}
