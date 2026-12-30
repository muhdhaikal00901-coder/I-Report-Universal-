using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Dashboard;

public sealed class ItProjectModel : WorkbookDashboardPageModel
{
    public ItProjectModel(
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

        // KPI 5 = Roadmap on-time delivery
        await LoadAsync(fy, "ItProject", 5);

        return Page();
    }
}
