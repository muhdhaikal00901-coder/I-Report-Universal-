using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.MIS;

public class MisDigitalAdoptionEntity
{
    [Key]
    public int Id { get; set; }
    public string FY { get; set; } = "";
    public string Month { get; set; } = "";
    public string UserId { get; set; } = "";
    public int MessageCount { get; set; }
}
