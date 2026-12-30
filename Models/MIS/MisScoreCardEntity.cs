using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisScoreCardEntity
{
    [Key]
    public int Id { get; set; }
    public int No { get; set; }
    public string FY { get; set; } = "";
    public string Category { get; set; } = "";
    public string Group { get; set; } = "";
    public string Date { get; set; } = "";
    public double? ScorecardIndicator { get; set; }
    public double? Finding { get; set; }
    public string Note { get; set; } = "";
}
