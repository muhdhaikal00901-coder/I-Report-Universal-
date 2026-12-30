using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Reports;

public sealed class SavedChartEntity
{
    [Key]
    public int Id { get; set; }
    public string PageKey { get; set; } = "";
    public string Title { get; set; } = "";
    public string ChartType { get; set; } = "";

    /// <summary>The dataset the fields belong to.</summary>
    [MaxLength(150)]
    public string DatasetKey { get; set; } = "";

    public string XField { get; set; } = "";
    public string YFieldsCsv { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
}
