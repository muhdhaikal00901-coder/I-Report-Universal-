using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Dashboard;

public sealed class CybersecurityModel : WorkbookDashboardPageModel
{
    public CybersecurityModel(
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

        // KPI 1 = Cyber Risk Incident
        await LoadAsync(fy, "Cybersecurity", 1);

        return Page();
    }
}
