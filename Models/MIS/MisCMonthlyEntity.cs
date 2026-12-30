using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisCMonthlyEntity
{
    [Key]
    public int Id { get; set; }
    public int No { get; set; }
    public string FY { get; set; } = "";
    public string DataDescription { get; set; } = "";
    public string ReportingMonth { get; set; } = "";
    public double? Cumulative { get; set; }
    public double? Average { get; set; }
    public double? Column1 { get; set; }
    public double? Column2 { get; set; }
}
