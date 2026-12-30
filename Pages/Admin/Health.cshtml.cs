using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Pages.Admin;

/// <summary>
/// One page that answers "is this system actually joined up?".
///
/// Every connection the application depends on was previously only
/// diagnosable by reading a log file or by trying the feature and watching it
/// fail: SQL Server, the Active Directory domain, SharePoint/Microsoft Graph,
/// the import storage folder. Each failed in its own place, with its own
/// wording, and some failed silently by design - SharePoint auto-sync skips
/// quietly when it is not configured, which is correct behaviour and
/// completely invisible.
///
/// This page checks all of them in one request, says which are live, and -
/// importantly - says WHY when one is not. The SharePoint test performs a
/// real Graph call rather than only inspecting appsettings, because
/// "configured" and "working" are different questions and only the second
/// one matters.
///
/// It also counts what has actually flowed through: datasets imported,
/// visuals built on them, relations defined. That turns "the sync says it
/// worked" into "the sync worked and the sheets reached the visuals".
/// </summary>
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HealthModel : BasePageModel
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly SharePointSyncService _sharePoint;
    private readonly SharePointSyncState _syncState;
    private readonly ActiveDirectoryService _directory;
    private readonly DataCatalogService _catalog;
    private readonly LogService _logs;

    public HealthModel(
        AppDbContext db,
        IConfiguration config,
        SharePointSyncService sharePoint,
        SharePointSyncState syncState,
        ActiveDirectoryService directory,
        DataCatalogService catalog,
        LogService logs)
    {
        _db = db;
        _config = config;
        _sharePoint = sharePoint;
        _syncState = syncState;
        _directory = directory;
        _catalog = catalog;
        _logs = logs;
    }

    public List<HealthCheck> Checks { get; } = new();
    public List<HealthCount> Counts { get; } = new();

    /// <summary>
    /// The last ten sync attempts, read from SQL rather than from the
    /// in-memory state - so the history survives a restart and "how long has
    /// this been failing" is answerable.
    /// </summary>
    public List<SyncRunEntity> RecentSyncs { get; private set; } = new();
    public string? TestResult { get; private set; }
    public bool TestFailed { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        await BuildAsync();
        return Page();
    }

    /// <summary>
    /// Runs a real SharePoint sync attempt and reports exactly what came
    /// back. This is the button that makes sync fixable without reading
    /// server logs: a wrong secret, a missing permission and an unshared
    /// file all fail differently, and the message says which.
    /// </summary>
    public async Task<IActionResult> OnPostTestSharePointAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        try
        {
            // RunAsync, not SyncAsync: the record carries Success and the row
            // count, where SyncAsync returns only the message and a failure is
            // indistinguishable from a success that imported nothing.
            var result = await _sharePoint.RunAsync(CurrentUser, force: true);

            TestFailed = !result.Success;
            TestResult = result.Rows > 0
                ? $"{result.Message} ({result.Rows:N0} row(s) imported.)"
                : result.Message;

            _logs.Add(CurrentUser, "SyncTest", "Admin/Health: " + result.Message);
        }
        catch (Exception ex)
        {
            TestFailed = true;
            TestResult = ex.Message;
            _logs.Add(CurrentUser, "SyncTest", "Admin/Health failed: " + ex.Message);
        }

        await BuildAsync();
        return Page();
    }

    private async Task BuildAsync()
    {
        // ---------------- SQL Server ----------------
        try
        {
            var canConnect = await _db.Database.CanConnectAsync();
            var name = _db.Database.GetDbConnection().Database;

            Checks.Add(new HealthCheck
            {
                Name = "SQL Server",
                Ok = canConnect,
                Detail = canConnect
                    ? $"Connected to database \"{name}\"."
                    : $"Cannot reach the database \"{name}\". Check ConnectionStrings:DefaultConnection.",
                Fix = canConnect
                    ? ""
                    : "appsettings.json → ConnectionStrings:DefaultConnection"
            });
        }
        catch (Exception ex)
        {
            Checks.Add(new HealthCheck
            {
                Name = "SQL Server",
                Ok = false,
                Detail = ex.Message,
                Fix = "appsettings.json → ConnectionStrings:DefaultConnection"
            });
        }

        // ---------------- Company sign-in ----------------
        Checks.Add(new HealthCheck
        {
            Name = "Company sign-in (Active Directory)",
            Ok = _directory.IsEnabled,
            Optional = true,
            Detail = _directory.StatusText(),
            Fix = _directory.IsEnabled ? "" : "appsettings.json → ActiveDirectory"
        });

        // ---------------- SharePoint ----------------
        var snapshot = _syncState.Snapshot();

        Checks.Add(new HealthCheck
        {
            Name = "SharePoint / OneDrive sync",
            Ok = _sharePoint.IsConfigured,
            Optional = true,
            // Deliberately does NOT mention tenant or client credentials. The
            // supported route is a shared link, which needs none, and naming
            // Azure settings here made an optional fallback look mandatory.
            Detail = _sharePoint.IsConfigured
                ? DescribeSync(snapshot)
                : "No link saved yet. Open Import Data, share the workbook as "
                  + "\"Anyone with the link\" and paste the link. No sign-in setup is needed.",
            Fix = _sharePoint.IsConfigured ? "" : "Import Data → Paste the link"
        });

        // ---------------- Auto-sync ----------------
        var minutes = SharePointAutoSyncService.EffectiveMinutes(_config);

        Checks.Add(new HealthCheck
        {
            Name = "Scheduled sync",
            Ok = minutes > 0 && _sharePoint.IsConfigured,
            Optional = true,
            Detail = minutes == 0
                ? "Off. Set SharePoint:AutoSyncMinutes to a number of minutes to run it automatically."
                : snapshot.NextAutoRunUtc is null
                    ? $"Every {minutes} minutes. Not yet scheduled - the first run starts shortly after startup."
                    : $"Every {minutes} minutes. Next run {snapshot.NextAutoRunUtc:yyyy-MM-dd HH:mm} UTC.",
            Fix = minutes > 0 ? "" : "appsettings.json → SharePoint:AutoSyncMinutes"
        });

        // ---------------- Import storage folder ----------------
        var storage = _config["ImportFiles:StoragePath"] ?? "";
        var storageOk = !string.IsNullOrWhiteSpace(storage) && Directory.Exists(storage);

        Checks.Add(new HealthCheck
        {
            Name = "Import storage folder",
            Ok = storageOk,
            Optional = true,
            Detail = string.IsNullOrWhiteSpace(storage)
                ? "Not set. \"Import from storage\" on the Import page has nowhere to read from."
                : storageOk
                    ? $"{storage} — {Directory.GetFiles(storage, "*.xls*").Length} workbook(s) found."
                    : $"{storage} does not exist on this server.",
            Fix = storageOk ? "" : "appsettings.json → ImportFiles:StoragePath"
        });

        try
        {
            RecentSyncs = await _db.SyncRuns
                .AsNoTracking()
                .OrderByDescending(x => x.StartedUtc)
                .Take(10)
                .ToListAsync();
        }
        catch
        {
            // The SQL check above already reported an unreachable database.
        }

        await BuildCountsAsync();
    }

    /// <summary>
    /// What has actually travelled through the system, end to end. Each count
    /// links to the page that owns it, so a gap is one click from the place
    /// that fills it.
    /// </summary>
    private async Task BuildCountsAsync()
    {
        try
        {
            var datasets = await _catalog.ListAsync();

            Counts.Add(new HealthCount
            {
                Label = "Datasets available",
                Value = datasets.Count,
                Hint = "Excel worksheets and database tables the whole system can read.",
                Page = "/DataTable/Index",
                PageLabel = "Data Explorer"
            });

            Counts.Add(new HealthCount
            {
                Label = "Rows across all datasets",
                Value = datasets.Sum(x => x.RowCount),
                Hint = "Everything imported so far.",
                Page = "/Import/Index",
                PageLabel = "Import Data"
            });
        }
        catch
        {
            // The catalog needs the database. The SQL check above has already
            // reported that, so this is not worth a second alarm.
        }

        try
        {
            Counts.Add(new HealthCount
            {
                Label = "Visuals built",
                Value = await _db.DashboardWidgets.CountAsync(),
                Hint = "Charts, cards and tables created in the Dashboard Widget Builder.",
                Page = "/DashboardWidget/Builder",
                PageLabel = "Widget Builder"
            });

            Counts.Add(new HealthCount
            {
                Label = "Calculated fields",
                Value = await _db.CalculatedFields.CountAsync(),
                Hint = "Formulas defined in Data Explorer that reach every chart as plain columns.",
                Page = "/DataTable/Index",
                PageLabel = "Data Explorer"
            });

            Counts.Add(new HealthCount
            {
                Label = "Member accounts",
                Value = await _db.Users.CountAsync(),
                Hint = "Local and company accounts that have signed in at least once.",
                Page = "/Member/Roles",
                PageLabel = "Member roles"
            });

            Counts.Add(new HealthCount
            {
                Label = "Activity log entries",
                Value = await _db.Logs.CountAsync(),
                Hint = "Every sign-in, import and administrative action.",
                Page = "/Log/Index",
                PageLabel = "Logs"
            });
        }
        catch
        {
            // Same reasoning as above.
        }
    }

    private static string DescribeSync(SharePointSyncSnapshot snapshot)
    {
        if (snapshot.LastAttemptUtc is null)
            return "Configured. Not run yet - press Test connection below.";

        var when = snapshot.LastAttemptUtc.Value.ToString("yyyy-MM-dd HH:mm") + " UTC";

        return snapshot.Failed
            ? $"Last attempt {when} failed: {snapshot.Message}"
            : $"Last attempt {when} succeeded. {snapshot.Message}";
    }
}

public sealed class HealthCheck
{
    public string Name { get; set; } = "";
    public bool Ok { get; set; }

    /// <summary>
    /// An optional check that is off reads amber, not red - SharePoint being
    /// unconfigured is a choice, while SQL being unreachable is a fault.
    /// </summary>
    public bool Optional { get; set; }

    public string Detail { get; set; } = "";

    /// <summary>Where to go to fix it. Blank when there is nothing to fix.</summary>
    public string Fix { get; set; } = "";

    public CardStatus Status => Ok
        ? CardStatus.Good
        : Optional ? CardStatus.Watch : CardStatus.Bad;
}

public sealed class HealthCount
{
    public string Label { get; set; } = "";
    public int Value { get; set; }
    public string Hint { get; set; } = "";
    public string Page { get; set; } = "";
    public string PageLabel { get; set; } = "";
}
