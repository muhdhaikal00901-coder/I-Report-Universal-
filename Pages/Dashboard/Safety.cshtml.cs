using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Dashboard;

public sealed class SafetyModel : WorkbookDashboardPageModel
{
    public SafetyModel(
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

        // KPI 7 = Number of Safety Accident, KPI 8 = Hiyari-Hatto submission per person monthly
        await LoadAsync(fy, "Safety", 7, 8);

        return Page();
    }
}
