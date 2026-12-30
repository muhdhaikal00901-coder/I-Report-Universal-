namespace MIS.KPI.Services.Import;

/// <summary>
/// Background timer that keeps the imported data in step with the SharePoint
/// workbook. Turn it on with SharePoint:AutoSyncMinutes in appsettings.json
/// (0 or missing = off, minimum 5). Each run only imports when the file changed.
/// </summary>
public sealed class SharePointAutoSyncService : BackgroundService
{
    private const int MinimumMinutes = 5;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly SharePointSyncState _state;
    private readonly ILogger<SharePointAutoSyncService> _logger;

    public SharePointAutoSyncService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        SharePointSyncState state,
        ILogger<SharePointAutoSyncService> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _state = state;
        _logger = logger;
    }

    /// <summary>Configured interval in minutes; 0 when auto-sync is off.</summary>
    public static int EffectiveMinutes(IConfiguration configuration)
    {
        var minutes = configuration.GetValue<int>("SharePoint:AutoSyncMinutes");
        return minutes <= 0 ? 0 : Math.Max(MinimumMinutes, minutes);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = EffectiveMinutes(_configuration);
        if (minutes == 0)
        {
            _logger.LogInformation("SharePoint auto-sync is off (SharePoint:AutoSyncMinutes not set).");
            return;
        }

        var interval = TimeSpan.FromMinutes(minutes);
        _logger.LogInformation("SharePoint auto-sync every {Minutes} minute(s).", minutes);

        try
        {
            // Let startup (database creation/migration) finish first.
            _state.SetNextAutoRun(DateTime.UtcNow.AddSeconds(30));
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(stoppingToken);

                _state.SetNextAutoRun(DateTime.UtcNow + interval);
                await Task.Delay(interval, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            // SharePointSyncService is scoped (uses the DbContext), so each run gets its own scope.
            using var scope = _scopeFactory.CreateScope();
            var sync = scope.ServiceProvider.GetRequiredService<SharePointSyncService>();

            await sync.LoadSavedLinksAsync(ct); // links pasted on the Import page live in SQL

            if (!sync.IsConfigured)
                return; // nothing to do until the SharePoint settings are filled in

            var result = await sync.RunAsync("system (auto-sync)", force: false, ct: ct);

            if (result.Success && !result.Skipped)
                _logger.LogInformation("SharePoint auto-sync: {Message}", result.Message);
            else if (!result.Success)
                _logger.LogWarning("SharePoint auto-sync: {Message}", result.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Never let one bad run stop the schedule.
            _logger.LogError(ex, "SharePoint auto-sync run crashed.");
        }
    }
}
