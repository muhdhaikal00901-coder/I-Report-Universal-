using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Logging;

namespace MIS.KPI.Helpers;

/// <summary>
/// Shared by the Log pages: builds per-session and per-user summaries.
///
/// Performance: SQL Server does the grouping, counting, ordering and paging.
/// Only the log rows belonging to the sessions/users on the CURRENT page are
/// loaded into memory (to build the readable "what they did" text). The old
/// version loaded the entire Logs table on every request.
/// </summary>
public static class LogSessions
{
    private const string LoginAction = "Login";
    private const string LogoutAction = "Logout";

    // ------------------------------------------------------------------
    // Sessions tab - one row per login session
    // ------------------------------------------------------------------
    public static async Task<(List<LogSessionSummary> Rows, int Total, int Page)> GetSessionPageAsync(
        AppDbContext db, int page, int pageSize)
    {
        var sessions = db.Logs
            .AsNoTracking()
            .Where(x => x.SessionId != "")
            .GroupBy(x => x.SessionId)
            .Select(g => new
            {
                SessionId = g.Key,
                FirstTs = g.Min(x => x.TimestampUtc),
                LoginTs = g.Min(x => x.Action == LoginAction ? (DateTime?)x.TimestampUtc : null)
            });

        var total = await sessions.CountAsync();
        page = ClampPage(page, pageSize, total);

        var pageIds = await sessions
            .OrderByDescending(x => x.LoginTs ?? x.FirstTs)
            .ThenBy(x => x.SessionId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => x.SessionId)
            .ToListAsync();

        if (pageIds.Count == 0)
            return (new List<LogSessionSummary>(), total, page);

        // Only the rows of the sessions being shown.
        var logs = await db.Logs
            .AsNoTracking()
            .Where(x => pageIds.Contains(x.SessionId))
            .OrderBy(x => x.TimestampUtc)
            .ToListAsync();

        var bySession = logs
            .GroupBy(x => x.SessionId)
            .ToDictionary(g => g.Key, BuildSessionSummary);

        // Keep the order SQL Server gave us (newest login first).
        var rows = pageIds
            .Where(bySession.ContainsKey)
            .Select(id => bySession[id])
            .ToList();

        return (rows, total, page);
    }

    // ------------------------------------------------------------------
    // By User tab - activity totalled per user
    // ------------------------------------------------------------------
    public static async Task<(List<UserLogSummary> Rows, int Total, int Page)> GetUserPageAsync(
        AppDbContext db, int page, int pageSize)
    {
        var users = db.Logs
            .AsNoTracking()
            .Where(x => x.SessionId != "")
            .GroupBy(x => x.UserName)
            .Select(g => new
            {
                UserName = g.Key,
                LoginCount = g.Select(x => x.SessionId).Distinct().Count(),
                LastTs = g.Max(x => x.TimestampUtc)
            });

        var total = await users.CountAsync();
        page = ClampPage(page, pageSize, total);

        var pageUsers = await users
            .OrderByDescending(x => x.LastTs)
            .ThenBy(x => x.UserName)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        if (pageUsers.Count == 0)
            return (new List<UserLogSummary>(), total, page);

        var names = pageUsers.Select(x => x.UserName).ToList();

        // Distinct (session, action, detail) rows for the users on this page.
        var actionRows = await db.Logs
            .AsNoTracking()
            .Where(x => names.Contains(x.UserName)
                        && x.SessionId != ""
                        && x.Action != LoginAction
                        && x.Action != LogoutAction)
            .Select(x => new { x.UserName, x.SessionId, x.Action, x.Detail })
            .Distinct()
            .ToListAsync();

        var actionCounts = actionRows
            .GroupBy(x => x.UserName)
            .ToDictionary(g => g.Key, g => g.Count());

        // Each page user's most recent session.
        var latestSessions = await db.Logs
            .AsNoTracking()
            .Where(x => names.Contains(x.UserName) && x.SessionId != "")
            .GroupBy(x => x.UserName)
            .Select(g => new
            {
                UserName = g.Key,
                SessionId = g.OrderByDescending(x => x.TimestampUtc)
                             .Select(x => x.SessionId)
                             .FirstOrDefault()
            })
            .ToListAsync();

        var latestIds = latestSessions
            .Select(x => x.SessionId)
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct()
            .ToList();

        var latestLogs = await db.Logs
            .AsNoTracking()
            .Where(x => latestIds.Contains(x.SessionId))
            .OrderBy(x => x.TimestampUtc)
            .ToListAsync();

        var latestSummaryBySession = latestLogs
            .GroupBy(x => x.SessionId)
            .ToDictionary(g => g.Key, g => BuildSessionSummary(g).ActionsSummary);

        var latestByUser = latestSessions
            .Where(x => !string.IsNullOrEmpty(x.SessionId))
            .ToDictionary(x => x.UserName, x => x.SessionId);

        var rows = pageUsers.Select(u => new UserLogSummary
        {
            UserName = u.UserName,
            LoginCount = u.LoginCount,
            ActionCount = actionCounts.TryGetValue(u.UserName, out var count) ? count : 0,
            LastActivityUtc = u.LastTs,
            LastSessionSummary =
                latestByUser.TryGetValue(u.UserName, out var sid)
                && sid is not null
                && latestSummaryBySession.TryGetValue(sid, out var text)
                    ? text
                    : "No activity recorded."
        }).ToList();

        return (rows, total, page);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------
    private static int ClampPage(int page, int pageSize, int total)
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        return Math.Min(Math.Max(1, page), totalPages);
    }

    private static LogSessionSummary BuildSessionSummary(
        IGrouping<string, LogActivityEntity> session)
    {
        var ordered = session
            .OrderBy(x => x.TimestampUtc)
            .ToList();

        var login = ordered.FirstOrDefault(x =>
            x.Action.Equals(LoginAction, StringComparison.OrdinalIgnoreCase));

        var loginTime = login?.TimestampUtc ?? ordered[0].TimestampUtc;
        var lastActivity = ordered[^1].TimestampUtc;

        var actions = ordered
            .Where(x => !x.Action.Equals(LoginAction, StringComparison.OrdinalIgnoreCase))
            .Where(x => !x.Action.Equals(LogoutAction, StringComparison.OrdinalIgnoreCase))
            .Select(FormatAction)
            .Distinct()
            .ToList();

        return new LogSessionSummary
        {
            SessionId = session.Key,
            UserName = ordered[0].UserName,
            LoginTimeUtc = loginTime,
            LastActivityUtc = lastActivity,
            ActionCount = actions.Count,
            HasLogout = ordered.Any(x =>
                x.Action.Equals(LogoutAction, StringComparison.OrdinalIgnoreCase)),
            ActionsSummary = actions.Count == 0
                ? "Logged in but no other activity was recorded."
                : string.Join(" • ", actions)
        };
    }

    private static string FormatAction(LogActivityEntity log)
    {
        if (string.IsNullOrWhiteSpace(log.Detail))
            return log.Action;

        return $"{log.Action}: {log.Detail}";
    }

    public static int NormalizePageSize(int pageSize) =>
        pageSize is 15 or 20 ? pageSize : 15;

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalMinutes < 1)
            return "Less than 1 min";

        if (duration.TotalHours < 1)
            return $"{duration.Minutes} min";

        return $"{(int)duration.TotalHours} hr {duration.Minutes} min";
    }
}
