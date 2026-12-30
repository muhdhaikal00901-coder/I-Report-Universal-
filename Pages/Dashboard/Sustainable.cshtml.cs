using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Dashboard;

public sealed class SustainableModel : WorkbookDashboardPageModel
{
    public SustainableModel(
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

        // KPI 3 = Resilience & Recoverability (Backup/DR), 4 = Helpdesk/Change Success,
        // 6 = Non-Conformance Report, 9 = ChatGPT Utilization, 10 = Kaizen Submission & Execution,
        // 11 = Training Hours, 12 = Controllable OPEX Reduction
        await LoadAsync(fy, "Sustainable", 3, 4, 6, 9, 10, 11, 12);

        return Page();
    }
}
