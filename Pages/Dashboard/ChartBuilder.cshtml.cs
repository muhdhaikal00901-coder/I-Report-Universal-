using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.Dashboard;

public sealed class ChartBuilderModel : BasePageModel
{
    private readonly AppDbContext _db;
    private readonly DataCatalogService _catalog;

    public ChartBuilderModel(AppDbContext db, DataCatalogService catalog)
    {
        _db = db;
        _catalog = catalog;
    }

    /// <summary>Everything the page shows.</summary>
    public ChartBuilderViewModel Data { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync(string? pageKey)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        var key = string.IsNullOrWhiteSpace(pageKey)
            ? "Dashboard"
            : pageKey;

        var charts = await _db.SavedCharts
            .Where(x => x.PageKey == key)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync();

        Data = new ChartBuilderViewModel
        {
            PageKey = key,
            Datasets = await _catalog.ListAsync(),
            SavedCharts = charts
        };
        return Page();
    }
}
