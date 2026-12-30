using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.Dashboard;

public sealed class MainModel : DashboardPageModel
{
    private readonly LogService _logs;

    public MainModel(
        MisDashboardService misDashboard,
        DashboardWidgetService widgets,
        LogService logs)
        : base(misDashboard, widgets)
    {
        _logs = logs;
    }

    /// <summary>Everything the page shows.</summary>
    public MainDashboardViewModel Data { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync(string? fy)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        var fiscalYear = await ResolveFiscalYearAsync(fy);

        Data = await _misDashboard.GetMainDashboardAsync(fiscalYear);

        await AddCustomWidgetsAsync(Data.CustomWidgets, "Dashboard");

        _logs.Add(CurrentUser, "Dashboard", "Dashboard/Main");
        return Page();
    }
}
