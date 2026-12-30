using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisSecurityThreatEntity
{
    [Key]
    public int Id { get; set; }
    public int No { get; set; }
    public string FY { get; set; } = "";
    public string Category { get; set; } = "";
    public string Group { get; set; } = "";
    public string Threat { get; set; } = "";
    public string Date { get; set; } = "";
    public double? Point { get; set; }
    public string Severity { get; set; } = "";
}
