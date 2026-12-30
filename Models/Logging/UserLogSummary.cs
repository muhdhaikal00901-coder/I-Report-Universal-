namespace MIS.KPI.Models.Logging;

public sealed class UserLogSummary
{
    public string UserName { get; set; } = "";

    public int LoginCount { get; set; }

    public int ActionCount { get; set; }

    public DateTime LastActivityUtc { get; set; }

    public string LastSessionSummary { get; set; } = "";
}
