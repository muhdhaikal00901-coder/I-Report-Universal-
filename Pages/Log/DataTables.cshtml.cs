using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Data;
using MIS.KPI.Models.Data;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.Log;

public sealed class DataTablesModel : BasePageModel
{
    private readonly DataCatalogService _catalog;

    public DataTablesModel(DataCatalogService catalog)
    {
        _catalog = catalog;
    }

    /// <summary>Everything the page shows.</summary>
    public List<DatasetInfo> Data { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync(int pageNumber = 1, int pageSize = 15)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        pageSize = LogSessions.NormalizePageSize(pageSize);
        var page = Math.Max(1, pageNumber);

        var tables = await _catalog.ListAsync();
        var totalItems = tables.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)pageSize));
        page = Math.Min(page, totalPages);

        ViewData["Pagination"] = new PaginationViewModel
        {
            CurrentPage = page,
            PageSize = pageSize,
            TotalItems = totalItems,
            Page = "/Log/DataTables",
            RouteValues = new Dictionary<string, string?>
            {
                ["pageSize"] = pageSize.ToString()
            }
        };

        Data = tables.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Page();
    }
}
