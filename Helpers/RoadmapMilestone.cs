using System.Globalization;

namespace MIS.KPI.Helpers;

/// <summary>The milestone KPI 5 is scored on: Roadmap:MilestoneName and Roadmap:MilestoneDue.</summary>
public sealed record RoadmapMilestone(string Name, DateTime Due)
{
    public static RoadmapMilestone From(IConfiguration configuration)
    {
        var name = configuration["Roadmap:MilestoneName"];
        var hasDue = DateTime.TryParseExact(
            configuration["Roadmap:MilestoneDue"], "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var due);

        return new RoadmapMilestone(
            string.IsNullOrWhiteSpace(name) ? "Demo milestone" : name.Trim(),
            hasDue ? due : new DateTime(2027, 3, 31));
    }

    public string DueText => Due.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
