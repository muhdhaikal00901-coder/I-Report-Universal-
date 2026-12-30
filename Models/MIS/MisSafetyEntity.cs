using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisSafetyEntity
{
    [Key]
    public int Id { get; set; }
    public string FY { get; set; } = "";
    public string Month { get; set; } = "";
    public string Type { get; set; } = "";
    public string Employee { get; set; } = "";
    public int Count { get; set; }
    public string Status { get; set; } = "";
}
