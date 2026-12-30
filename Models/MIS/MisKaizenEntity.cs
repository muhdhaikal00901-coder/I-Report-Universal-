using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisKaizenEntity
{
    [Key]
    public int Id { get; set; }
    public int No { get; set; }
    public string Date { get; set; } = "";
    public string FY { get; set; } = "";
    public string KaizenNo { get; set; } = "";
    public string Group { get; set; } = "";
    public string Pic { get; set; } = "";
    public string Status { get; set; } = "";
    public string Description { get; set; } = "";
    public string Purpose { get; set; } = "";
    public string SystemEnhancement { get; set; } = "";
    public string Security { get; set; } = "";
    public string FiveS { get; set; } = "";
    public string Safety { get; set; } = "";
    public string Quality { get; set; } = "";
    public string Delivery { get; set; } = "";
    public string Cost { get; set; } = "";
    public string Digital { get; set; } = "";
}
