using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Logging;

public class LogActivityEntity
{
    [Key]
    public int Id { get; set; }

    public DateTime TimestampUtc { get; set; }

    public string UserName { get; set; } = "";

    public string Action { get; set; } = "";

    public string Detail { get; set; } = "";

    [MaxLength(100)]
    public string SessionId { get; set; } = "";
}
