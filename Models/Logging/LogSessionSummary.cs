namespace MIS.KPI.Models.Logging;

public sealed class LogSessionSummary
{
    public string SessionId { get; set; } = "";

    public string UserName { get; set; } = "";

    public DateTime LoginTimeUtc { get; set; }

    public DateTime LastActivityUtc { get; set; }

    public int ActionCount { get; set; }

    public bool HasLogout { get; set; }

    public string ActionsSummary { get; set; } = "";

    public TimeSpan Duration => LastActivityUtc - LoginTimeUtc;
}
