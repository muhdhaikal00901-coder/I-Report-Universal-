using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Helpers;

/// <summary>
/// Shared back-end for the Dashboard pages: default fiscal year and the
/// user-built visuals added below each dashboard.
/// </summary>
public abstract class DashboardPageModel : BasePageModel
{
    protected const string FiscalYear = "FY2627";

    protected readonly MisDashboardService _misDashboard;
    protected readonly DashboardWidgetService _widgets;

    protected DashboardPageModel(MisDashboardService misDashboard, DashboardWidgetService widgets)
    {
        _misDashboard = misDashboard;
        _widgets = widgets;
    }

    /// <summary>The ?fy= value, or the fiscal year the imported data actually holds.</summary>
    protected async Task<string> ResolveFiscalYearAsync(string? fy)
    {
        return string.IsNullOrWhiteSpace(fy)
            ? await _misDashboard.ResolveFiscalYearAsync(FiscalYear)
            : fy;
    }

    protected async Task AddCustomWidgetsAsync(
        List<DashboardWidgetDataViewModel> target,
        string pageKey)
    {
        var widgets = await _widgets.GetWidgetsAsync(
            pageKey,
            CurrentUser,
            IsAdmin);

        foreach (var widget in widgets)
        {
            try
            {
                var visual = await _widgets.BuildAsync(widget);

                visual.CanManage = IsAdmin ||
                    widget.OwnerUserName.Equals(
                        CurrentUser,
                        StringComparison.OrdinalIgnoreCase);

                target.Add(visual);
            }
            catch (InvalidOperationException)
            {
                // A broken custom visual must not prevent the standard dashboard
                // from displaying the imported workbook data.
            }
        }
    }
}

/// <summary>
/// Shared back-end for the workbook dashboard pages (IT Performance,
/// IT Project, Cybersecurity, Sustainable, Safety, Management Committee):
/// same data loading, different page key and KPI numbers.
/// </summary>
public abstract class WorkbookDashboardPageModel : DashboardPageModel
{
    private readonly WorkbookDataPageService _workbookData;

    protected WorkbookDashboardPageModel(
        MisDashboardService misDashboard,
        DashboardWidgetService widgets,
        WorkbookDataPageService workbookData)
        : base(misDashboard, widgets)
    {
        _workbookData = workbookData;
    }

    /// <summary>Everything the page shows.</summary>
    public WorkbookDataPageViewModel Data { get; private set; } = new();

    /// <summary>Loads the page's workbook data plus the KPIs it owns (none = no KPI table).</summary>
    protected async Task LoadAsync(string? fy, string pageKey, params int[] kpiIds)
    {
        var fiscalYear = await ResolveFiscalYearAsync(fy);

        Data = await _workbookData.GetPageAsync(pageKey, fiscalYear);
        if (kpiIds.Length > 0)
            Data.RelatedKpis = await _misDashboard.GetKpiCatalogAsync(fiscalYear, kpiIds);
        await AddCustomWidgetsAsync(Data.CustomWidgets, pageKey);
    }
}
