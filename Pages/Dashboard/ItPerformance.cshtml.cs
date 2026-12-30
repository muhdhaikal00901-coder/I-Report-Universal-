using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Dashboard;

public sealed class ItPerformanceModel : WorkbookDashboardPageModel
{
    public ItPerformanceModel(
        MisDashboardService misDashboard,
        DashboardWidgetService widgets,
        WorkbookDataPageService workbookData)
        : base(misDashboard, widgets, workbookData)
    {
    }

    // Show the page.
    public async Task<IActionResult> OnGetAsync(string? fy)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        // KPI 2 = Critical IT Service Availability
        await LoadAsync(fy, "ItPerformance", 2);

        return Page();
    }
}
