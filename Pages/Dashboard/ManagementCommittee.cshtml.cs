using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Dashboard;

public sealed class ManagementCommitteeModel : WorkbookDashboardPageModel
{
    public ManagementCommitteeModel(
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

        // No KPI table on this page.
        await LoadAsync(fy, "ManagementCommittee");

        return Page();
    }
}
