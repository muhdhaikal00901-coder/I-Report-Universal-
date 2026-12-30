using Azure.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Graph.Models.ODataErrors;
using System.Net.Http.Headers;
using MIS.KPI.Data;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Services.Import;

/// <summary>Outcome of one SharePoint sync attempt.</summary>
public sealed record SharePointSyncResult(
    bool Success,
    bool Skipped,
    string Message,
    int Rows = 0,
    int WarningCount = 0);

/// <summary>Read-only copy of the sync state, for showing on the Import page.</summary>
public sealed record SharePointSyncSnapshot(
    DateTime? LastAttemptUtc,
    DateTime? LastImportUtc,
    DateTime? NextAutoRunUtc,
    string Message,
    bool Failed);

/// <summary>
/// Shared (singleton) memory of the last sync: which file version was imported,
/// when, and how it went. Also holds the gate that stops a manual sync and the
/// scheduled sync from running at the same time.
/// State is kept in memory, so after an app restart the first sync imports once
/// even if the file is unchanged (the import itself is safe to repeat).
/// </summary>
public sealed class SharePointSyncState
{
    private readonly object _lock = new();
    private readonly Dictionary<string, string> _versions = new();

    private DateTime? _lastAttemptUtc;
    private DateTime? _lastImportUtc;
    private DateTime? _nextAutoRunUtc;
    private string _message = "";
    private bool _failed;

    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>Links pasted on the Import page, saved in SQL (cached here). Null = not loaded yet.</summary>
    public List<string>? SavedLinks { get; set; }

    /// <summary>Most recently pasted link (used to pre-fill the Import page box).</summary>
    public string? LastPastedLink => SavedLinks is { Count: > 0 } list ? list[^1] : null;

    /// <summary>File version (cTag/eTag) last imported for one link, or null.</summary>
    public string? GetVersion(string key)
    {
        lock (_lock) return _versions.TryGetValue(key, out var v) ? v : null;
    }

    public void SetVersion(string key, string? version)
    {
        lock (_lock)
        {
            if (version is null) _versions.Remove(key);
            else _versions[key] = version;
        }
    }

    public void RecordRun(string message, bool failed, bool imported)
    {
        lock (_lock)
        {
            _lastAttemptUtc = DateTime.UtcNow;
            if (imported) _lastImportUtc = _lastAttemptUtc;
            _message = message;
            _failed = failed;
        }
    }

    /// <summary>True when the previous run failed with this same message.</summary>
    public bool IsRepeatFailure(string message)
    {
        lock (_lock) return _failed && _message == message;
    }

    public void SetNextAutoRun(DateTime? utc)
    {
        lock (_lock) _nextAutoRunUtc = utc;
    }

    public SharePointSyncSnapshot Snapshot()
    {
        lock (_lock)
            return new SharePointSyncSnapshot(
                _lastAttemptUtc, _lastImportUtc, _nextAutoRunUtc, _message, _failed);
    }
}

/// <summary>
/// Downloads every Excel workbook listed under "SyncDatabaseLinks" in
/// appsettings.json (each Url can be a normal SharePoint / OneDrive share link
/// or a direct file URL) and imports them. The older single-file settings
/// (SharePoint:SiteUrl + SharePoint:ExcelFilePath) still work as one extra source.
/// Used by the "Sync SharePoint workbook" button (always imports) and by
/// <see cref="SharePointAutoSyncService"/> (imports only files that changed).
/// One link failing never stops the others.
///
/// Every pasted/linked source is tried anonymously first (a plain HTTPS GET, no
/// sign-in) - this works when the file's sharing is set to "Anyone with the link
/// can view". Only if that fails, and only for sources that actually need it
/// (the older SiteUrl+ExcelFilePath setting always needs it), does this fall
/// back to Microsoft Graph, which needs SharePoint:TenantId/ClientId/ClientSecret
/// in appsettings.json.
/// </summary>
public sealed class SharePointSyncService
{
    private readonly IConfiguration _configuration;
    private readonly ExcelImportService _excelImport;
    private readonly LogService _logs;
    private readonly SharePointSyncState _state;
    private readonly AutoLinkService _autoLink;
    private readonly IHttpClientFactory _httpClientFactory;

    // Resolved per write rather than injected: this service is used by the
    // scheduled background worker, whose scope outlives any single DbContext.
    private readonly IServiceScopeFactory _scopeFactory;

    public SharePointSyncService(
        IConfiguration configuration,
        ExcelImportService excelImport,
        LogService logs,
        SharePointSyncState state,
        AutoLinkService autoLink,
        IHttpClientFactory httpClientFactory,
        IServiceScopeFactory scopeFactory)
    {
        _configuration = configuration;
        _excelImport = excelImport;
        _logs = logs;
        _state = state;
        _autoLink = autoLink;
        _httpClientFactory = httpClientFactory;
        _scopeFactory = scopeFactory;
    }

    /// <summary>One thing to sync. ShareUrl is null for the older site + path settings.</summary>
    private sealed record SyncSource(string Name, string Key, string? ShareUrl);

    private sealed class SyncSourceException : Exception
    {
        public SyncSourceException(string message) : base(message) { }
    }

    /// <summary>
    /// True when there is at least one link/source to sync. A pasted link no
    /// longer needs the Azure credentials filled in - it just needs to be
    /// shared as "Anyone with the link can view". Only the older
    /// SiteUrl+ExcelFilePath setting still requires the Azure credentials.
    /// </summary>
    public bool IsConfigured => Sources().Count > 0;

    /// <summary>Manual sync (kept for existing callers): always imports, returns the message.</summary>
    public async Task<string> SyncAsync(string username)
        => (await RunAsync(username, force: true)).Message;

    /// <summary>
    /// Runs one sync over all links. When <paramref name="force"/> is false, a file
    /// that has not changed since its last successful import is skipped.
    /// </summary>
    public async Task<SharePointSyncResult> RunAsync(
        string username, bool force, CancellationToken ct = default)
    {
        await LoadSavedLinksAsync(ct);
        var sources = Sources();

        if (sources.Count == 0)
        {
            return new SharePointSyncResult(false, false,
                "No SharePoint / OneDrive link is set up yet. Paste a link on the Import page " +
                "(share it as \"Anyone with the link can view\" first), or add one under SyncDatabaseLinks in appsettings.json.");
        }

        var startedUtc = DateTime.UtcNow;

        // One sync at a time (manual button vs. scheduled run).
        if (!await _state.Gate.WaitAsync(0, ct))
        {
            return new SharePointSyncResult(false, false,
                "A SharePoint sync is already running. Try again in a moment.");
        }

        try
        {
            // Built lazily, and only if a source actually needs Microsoft Graph
            // (an anonymous link that failed, or the older SiteUrl+ExcelFilePath
            // setting, which always needs it). Most pasted links never touch this.
            GraphServiceClient? graph = null;

            var runStartUtc = DateTime.UtcNow.AddSeconds(-5);
            var imported = 0;
            var unchanged = 0;
            var failures = new List<string>();
            var totalRows = 0;
            var totalWarnings = 0;

            foreach (var source in sources)
            {
                ct.ThrowIfCancellationRequested();

                try
                {
                    Stream? content = null;
                    string fileName = source.Name;
                    string? version = null;

                    // Step 1: try a plain, anonymous HTTPS download - no sign-in,
                    // works when the file is shared as "Anyone with the link".
                    if (source.ShareUrl is not null)
                    {
                        var anon = await TryAnonymousDownloadAsync(source.ShareUrl, ct);
                        if (anon is not null)
                        {
                            content = anon.Value.Content;
                            if (!string.IsNullOrWhiteSpace(anon.Value.FileName)) fileName = anon.Value.FileName!;
                            version = anon.Value.Version;
                        }
                    }

                    // Step 2: fall back to Microsoft Graph - needed for the older
                    // SiteUrl+ExcelFilePath source, or if the anonymous download
                    // above didn't work (link not public, or SharePoint blocked it).
                    if (content is null)
                    {
                        if (!CredentialSettings().All(x => !string.IsNullOrWhiteSpace(x)))
                        {
                            // The fix is almost always one sharing setting, so that is
                            // what the message leads with. Sending somebody to Azure
                            // to register an application - when re-sharing the file
                            // takes ten seconds - is the wrong first instruction.
                            throw new SyncSourceException(source.ShareUrl is not null
                                ? "could not be opened. In SharePoint or OneDrive, press Share on the " +
                                  "workbook, set it to \"Anyone with the link\" with View permission, " +
                                  "copy that link and paste it here again. No sign-in setup is needed " +
                                  "when the link is shared that way."
                                : "the older SiteUrl/ExcelFilePath setting needs Azure credentials. " +
                                  "Paste a share link on the Import page instead - that route needs none.");
                        }

                        graph ??= BuildGraphClient();
                        var (item, open) = await ResolveAsync(graph, source, ct);

                        if (item?.Id is null)
                            throw new SyncSourceException("the file was not found, or the app cannot access it.");

                        // cTag changes whenever the file's content changes; eTag is the fallback.
                        version = item.CTag ?? item.ETag;

                        if (!force && version is not null && version == _state.GetVersion(source.Key))
                        {
                            unchanged++;
                            continue;
                        }

                        await using var graphStream = await open()
                            ?? throw new SyncSourceException("SharePoint returned an empty file stream.");

                        var buffer = new MemoryStream();
                        await graphStream.CopyToAsync(buffer, ct);
                        buffer.Position = 0;
                        content = buffer;
                        fileName = string.IsNullOrWhiteSpace(item.Name) ? source.Name : item.Name;
                    }
                    else if (!force && version is not null && version == _state.GetVersion(source.Key))
                    {
                        unchanged++;
                        content.Dispose();
                        continue;
                    }

                    if (content is null)
                        throw new SyncSourceException("no file content was received.");

                    await using (content)
                    {
                        var (rows, warnings) = await _excelImport.ImportAsync(content, fileName);

                        totalRows += rows;
                        totalWarnings += warnings.Count;
                        imported++;
                        _state.SetVersion(source.Key, version);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw; // app is shutting down
                }
                catch (ODataError graphError)
                {
                    // Graph puts the useful reason (no access, not found) here.
                    failures.Add($"'{source.Name}': {graphError.Error?.Message ?? graphError.Message}");
                }
                catch (Exception ex)
                {
                    failures.Add($"'{source.Name}': {ex.Message}");
                }
            }

            // ---- link the new data with what is already in the system ------
            var linkNote = "";
            if (imported > 0)
            {
                try
                {
                    var link = await _autoLink.RunAsync(runStartUtc, username, ct);
                    if (link.Created > 0 || link.Refreshed > 0)
                        linkNote = $"auto-linked with existing data ({link.Created} new relation(s), {link.Refreshed} refreshed)";
                    if (link.Notes.Count > 0)
                        linkNote += (linkNote.Length > 0 ? "; " : "auto-link notes: ") + string.Join("; ", link.Notes.Take(3));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // The data is already imported - never fail the sync because linking failed.
                    linkNote = "auto-link skipped: " + ex.Message;
                }
            }

            // ---- build the one-line summary --------------------------------
            var parts = new List<string>();
            if (imported > 0)
                parts.Add($"imported {imported} file(s), {totalRows} rows"
                    + (totalWarnings > 0 ? $" ({totalWarnings} warning(s))" : ""));
            if (unchanged > 0)
                parts.Add($"{unchanged} file(s) unchanged");
            if (linkNote.Length > 0)
                parts.Add(linkNote);

            string message;
            if (failures.Count == 0 && imported == 0)
                message = "SharePoint files have not changed since the last sync - nothing imported.";
            else if (failures.Count == 0)
                message = "SharePoint sync completed: " + string.Join(", ", parts) + ".";
            else
                message = "SharePoint sync finished with errors"
                    + (parts.Count > 0 ? " (" + string.Join(", ", parts) + ")" : "")
                    + ". Failed: " + string.Join("; ", failures);

            var failed = failures.Count > 0;

            // A scheduled run that keeps failing the same way must not fill the log.
            if (failed && !_state.IsRepeatFailure(message))
                _logs.Add(username, "SharePointSyncError", message);
            if (imported > 0)
                _logs.Add(username, "SharePointSync", message);

            _state.RecordRun(message, failed, imported > 0);

            RecordRunRow(
                startedUtc, username, force, !failed, !failed && imported == 0,
                sources.Count, totalRows, totalWarnings, message);

            return new SharePointSyncResult(
                !failed, !failed && imported == 0, message, totalRows, totalWarnings);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Sign-in problems (wrong tenant / client id / secret) land here.
            var message = $"SharePoint sync failed: {ex.Message}";
            if (!_state.IsRepeatFailure(message))
                _logs.Add(username, "SharePointSyncError", message);

            _state.RecordRun(message, failed: true, imported: false);

            RecordRunRow(
                startedUtc, username, force, success: false, skipped: false,
                sourceCount: 0, rows: 0, warnings: 0, message: message);

            return new SharePointSyncResult(false, false, message);
        }
        finally
        {
            _state.Gate.Release();
        }
    }

    /// <summary>
    /// Writes one row of sync history to SQL, so the record survives a
    /// restart and System health can show more than this process's lifetime.
    ///
    /// Never throws. A sync that worked must not be reported as failed
    /// because the audit row could not be written, and a sync that failed
    /// because SQL is down would otherwise fail twice over.
    /// </summary>
    private void RecordRunRow(
        DateTime startedUtc,
        string username,
        bool force,
        bool success,
        bool skipped,
        int sourceCount,
        int rows,
        int warnings,
        string message)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            db.SyncRuns.Add(new SyncRunEntity
            {
                StartedUtc = startedUtc,
                FinishedUtc = DateTime.UtcNow,
                Trigger = force ? "Manual" : "Scheduled",
                RunBy = username ?? "",
                Success = success,
                Skipped = skipped,
                SourceCount = sourceCount,
                RowsImported = rows,
                WarningCount = warnings,
                Message = message.Length > 2000 ? message[..2000] : message
            });

            db.SaveChanges();
        }
        catch
        {
            // See the summary.
        }
    }

    /// <summary>Builds the Graph client from the SharePoint:TenantId/ClientId/ClientSecret settings.</summary>
    private GraphServiceClient BuildGraphClient()
    {
        var credential = new ClientSecretCredential(
            _configuration["SharePoint:TenantId"]!,
            _configuration["SharePoint:ClientId"]!,
            _configuration["SharePoint:ClientSecret"]!,
            new TokenCredentialOptions
            {
                AuthorityHost = AzureAuthorityHosts.AzurePublicCloud
            });

        return new GraphServiceClient(credential, new[] { "https://graph.microsoft.com/.default" });
    }

    /// <summary>
    /// Tries to download a pasted SharePoint/OneDrive share link with a plain,
    /// unauthenticated HTTPS GET. This only succeeds when the link's sharing is
    /// set to "Anyone with the link can view" - any sign-in wall (redirect to a
    /// login page, a 401/403) is treated as "can't do this anonymously" and the
    /// caller falls back to Microsoft Graph. Returns null on any failure.
    /// </summary>
    private async Task<(MemoryStream Content, string? FileName, string? Version)?> TryAnonymousDownloadAsync(
        string shareUrl, CancellationToken ct)
    {
        try
        {
            var client = _httpClientFactory.CreateClient(nameof(SharePointSyncService));
            client.Timeout = TimeSpan.FromSeconds(100);

            using var response = await client.GetAsync(
                ToDirectDownloadUrl(shareUrl), HttpCompletionOption.ResponseHeadersRead, ct);

            if (!response.IsSuccessStatusCode) return null;

            // A sign-in wall or the normal SharePoint web viewer both come back
            // as an HTML page, not the file - that means anonymous access is off.
            var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase)) return null;

            var buffer = new MemoryStream();
            await response.Content.CopyToAsync(buffer, ct);
            if (buffer.Length == 0) return null;
            buffer.Position = 0;

            var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
                ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
            var version = response.Headers.ETag?.Tag ?? response.Content.Headers.LastModified?.ToString("O");

            return (buffer, fileName, version);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Any network/parse failure here just means "try Graph instead".
            return null;
        }
    }

    /// <summary>
    /// Converts a SharePoint/OneDrive share link into a form that streams the raw
    /// file for an anonymous GET, when the link is shared as "Anyone with the link".
    /// A OneDrive "1drv.ms" short link and most direct file URLs already work as-is
    /// (HttpClient follows the redirect automatically).
    /// </summary>
    private static string ToDirectDownloadUrl(string shareUrl)
    {
        var url = (shareUrl ?? "").Trim();

        // People paste what the Share dialog gives them, and that is not one
        // shape. Each branch below is a form seen in the wild; handling them
        // here is the difference between "paste the link" working first time
        // and somebody being told to go and register an Azure application.
        if (url.Contains("1drv.ms", StringComparison.OrdinalIgnoreCase))
            return url;                                     // short link; the redirect resolves it

        if (url.Contains("download=1", StringComparison.OrdinalIgnoreCase))
            return url;                                     // already a direct download

        // "Open in browser" links carry ?web=1, which returns the viewer page
        // rather than the file. Dropping it is what makes the same link work.
        url = url.Replace("?web=1", "?", StringComparison.OrdinalIgnoreCase)
                 .Replace("&web=1", "", StringComparison.OrdinalIgnoreCase);

        // The copy-link button on an open workbook produces a /:x:/g/ URL with
        // an ?e= token. download=1 turns that into the file itself.
        if (url.Contains("sharepoint.com", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("onedrive.live.com", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("my.microsoftpersonal", StringComparison.OrdinalIgnoreCase))
        {
            var separator = url.Contains('?') ? "&" : "?";
            if (url.EndsWith('?') || url.EndsWith('&')) separator = "";
            return url + separator + "download=1";
        }

        return url;
    }

    /// <summary>
    /// A quick sanity check on a pasted link, so an obvious mistake is caught
    /// on the page instead of surfacing as a failed sync minutes later.
    /// Returns null when the link looks usable.
    /// </summary>
    public static string? DescribeLinkProblem(string? url)
    {
        var text = (url ?? "").Trim();

        if (text.Length == 0)
            return "Paste the link you copied from SharePoint or OneDrive.";

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return "That does not look like a web address. It should start with https://";

        var host = uri.Host;

        var known =
            host.Contains("sharepoint.com", StringComparison.OrdinalIgnoreCase) ||
            host.Contains("onedrive.live.com", StringComparison.OrdinalIgnoreCase) ||
            host.Contains("1drv.ms", StringComparison.OrdinalIgnoreCase);

        // A plain file URL on some other server is allowed - it is simply
        // fetched as-is - so this is a note rather than a refusal.
        if (!known && !text.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
                   && !text.EndsWith(".xls", StringComparison.OrdinalIgnoreCase))
        {
            return "That is not a SharePoint or OneDrive link and does not end in .xlsx. " +
                   "It will still be tried, but check you copied the right one.";
        }

        return null;
    }

    /// <summary>
    /// Finds the file for one source and returns its metadata plus a function that
    /// opens the file content.
    /// </summary>
    private async Task<(DriveItem? Item, Func<Task<Stream?>> Open)> ResolveAsync(
        GraphServiceClient graph, SyncSource source, CancellationToken ct)
    {
        // Any pasted link (share link or direct file URL): Graph's /shares endpoint
        // accepts the URL itself, encoded as "u!" + base64url.
        if (source.ShareUrl is not null)
        {
            var shareId = EncodeShareUrl(source.ShareUrl);
            var shared = await graph.Shares[shareId].DriveItem.GetAsync(cancellationToken: ct);
            return (shared, () => graph.Shares[shareId].DriveItem.Content.GetAsync(cancellationToken: ct));
        }

        // Older single-file settings: SiteUrl + optional LibraryName + ExcelFilePath.
        var siteUrl = _configuration["SharePoint:SiteUrl"]!;
        var filePath = _configuration["SharePoint:ExcelFilePath"]!.Trim().Trim('/');
        var libraryName = _configuration["SharePoint:LibraryName"]?.Trim();

        var uri = new Uri(siteUrl);
        var site = await graph.Sites[$"{uri.Host}:/{uri.AbsolutePath.Trim('/')}"]
            .GetAsync(cancellationToken: ct);

        if (site?.Id is null)
            throw new SyncSourceException("the SharePoint site could not be found. Check SharePoint:SiteUrl.");

        Drive? drive;
        if (string.IsNullOrWhiteSpace(libraryName))
        {
            drive = await graph.Sites[site.Id].Drive.GetAsync(cancellationToken: ct);
        }
        else
        {
            var drives = await graph.Sites[site.Id].Drives.GetAsync(cancellationToken: ct);
            drive = drives?.Value?.FirstOrDefault(d =>
                string.Equals(d.Name, libraryName, StringComparison.OrdinalIgnoreCase));

            if (drive is null)
                throw new SyncSourceException($"the document library '{libraryName}' was not found on the site.");
        }

        if (drive?.Id is null)
            throw new SyncSourceException("no SharePoint document library was found.");

        var driveId = drive.Id;
        var item = await graph.Drives[driveId].Root.ItemWithPath(filePath).GetAsync(cancellationToken: ct);

        if (item?.Id is null)
            throw new SyncSourceException($"the Excel file was not found: {filePath}");

        var itemId = item.Id;
        return (item, () => graph.Drives[driveId].Items[itemId].Content.GetAsync(cancellationToken: ct));
    }

    /// <summary>Graph "shares" id for a URL: "u!" + base64url(url), no padding.</summary>
    private static string EncodeShareUrl(string url)
    {
        var base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(url))
            .TrimEnd('=')
            .Replace('/', '_')
            .Replace('+', '-');

        return "u!" + base64;
    }

    /// <summary>Links from appsettings "SyncDatabaseLinks" (placeholders ignored) + the older single file.</summary>
    private List<SyncSource> Sources()
    {
        var list = new List<SyncSource>();

        foreach (var entry in _configuration.GetSection("SyncDatabaseLinks").GetChildren())
        {
            var url = entry["Url"]?.Trim();

            // Empty, or untouched placeholders ("PASTE THE SHAREPOINT LINK HERE", example.com).
            if (!IsRealLink(url) ||
                url!.Contains("example.com", StringComparison.OrdinalIgnoreCase))
                continue;

            var name = string.IsNullOrWhiteSpace(entry["Name"]) ? url : entry["Name"]!.Trim();
            list.Add(new SyncSource(name, "link:" + url, url));
        }

        // Links pasted on the Import page (stored in the SQL database).
        foreach (var saved in _state.SavedLinks ?? new List<string>())
        {
            if (list.Any(s => s.ShareUrl == saved)) continue;
            list.Add(new SyncSource("Pasted link", "link:" + saved, saved));
        }

        var siteUrl = _configuration["SharePoint:SiteUrl"];
        var filePath = _configuration["SharePoint:ExcelFilePath"];
        if (!string.IsNullOrWhiteSpace(siteUrl) && !string.IsNullOrWhiteSpace(filePath))
        {
            list.Add(new SyncSource(
                System.IO.Path.GetFileName(filePath.Trim().Trim('/')),
                $"path:{siteUrl}|{filePath}",
                null));
        }

        return list;
    }

    private static bool IsRealLink(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    // ---- links stored in SQL ------------------------------------------------

    private string SqlConnectionString() =>
        _configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("DefaultConnection is not configured.");

    private const string EnsureTableSql = @"
IF OBJECT_ID(N'dbo.SharePointSyncLinks', N'U') IS NULL
CREATE TABLE dbo.SharePointSyncLinks
(
    Id INT IDENTITY(1,1) PRIMARY KEY,
    Url NVARCHAR(2000) NOT NULL,
    AddedBy NVARCHAR(200) NULL,
    AddedUtc DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);";

    /// <summary>Loads the pasted links from SQL once (creates the table on first use).</summary>
    public async Task LoadSavedLinksAsync(CancellationToken ct = default)
    {
        if (_state.SavedLinks is not null) return;

        try
        {
            await using var connection = new SqlConnection(SqlConnectionString());
            await connection.OpenAsync(ct);

            await using (var create = new SqlCommand(EnsureTableSql, connection))
                await create.ExecuteNonQueryAsync(ct);

            var links = new List<string>();
            await using var select = new SqlCommand(
                "SELECT Url FROM dbo.SharePointSyncLinks ORDER BY Id", connection);
            await using var reader = await select.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                links.Add(reader.GetString(0));

            _state.SavedLinks = links;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Database unreachable: leave the cache unset so the next call retries.
            _logs.Add("system", "SharePointSyncError", "Could not read saved SharePoint links: " + ex.Message);
        }
    }

    /// <summary>Saves a pasted link in SQL (once) so it survives restarts and is used by auto-sync.</summary>
    public async Task SaveLinkAsync(string url, string username, CancellationToken ct = default)
    {
        url = url.Trim();
        await LoadSavedLinksAsync(ct);

        await using var connection = new SqlConnection(SqlConnectionString());
        await connection.OpenAsync(ct);

        await using (var create = new SqlCommand(EnsureTableSql, connection))
            await create.ExecuteNonQueryAsync(ct);

        await using var upsert = new SqlCommand(@"
IF NOT EXISTS (SELECT 1 FROM dbo.SharePointSyncLinks WHERE Url = @url)
    INSERT INTO dbo.SharePointSyncLinks (Url, AddedBy) VALUES (@url, @user);", connection);
        upsert.Parameters.AddWithValue("@url", url);
        upsert.Parameters.AddWithValue("@user", (object?)username ?? DBNull.Value);
        await upsert.ExecuteNonQueryAsync(ct);

        var list = _state.SavedLinks ??= new List<string>();
        list.Remove(url);
        list.Add(url); // newest last, so it pre-fills the box
    }

    /// <summary>Removes one saved link from SQL.</summary>
    public async Task RemoveLinkAsync(string url, CancellationToken ct = default)
    {
        await LoadSavedLinksAsync(ct);

        await using var connection = new SqlConnection(SqlConnectionString());
        await connection.OpenAsync(ct);
        await using var delete = new SqlCommand(
            "IF OBJECT_ID(N'dbo.SharePointSyncLinks', N'U') IS NOT NULL DELETE FROM dbo.SharePointSyncLinks WHERE Url = @url", connection);
        delete.Parameters.AddWithValue("@url", url.Trim());
        await delete.ExecuteNonQueryAsync(ct);

        _state.SavedLinks?.Remove(url.Trim());
    }

    private IEnumerable<string?> CredentialSettings()
    {
        yield return _configuration["SharePoint:TenantId"];
        yield return _configuration["SharePoint:ClientId"];
        yield return _configuration["SharePoint:ClientSecret"];
    }
}
