using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Models.Data;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.CustomData;

/// <summary>
/// URL: /CustomData. Handlers: ListJson and DataJson (GET, JSON) at
/// /CustomData/ListJson and /CustomData/DataJson.
/// </summary>
public sealed class IndexModel : BasePageModel
{
    private readonly DynamicSheetImportService _dynamic;

    public IndexModel(DynamicSheetImportService dynamic)
    {
        _dynamic = dynamic;
    }

    /// <summary>Everything the page shows.</summary>
    public List<DynamicTableCatalogEntity> Data { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync(int pageNumber = 1, int pageSize = 15)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        pageSize = NormalizePageSize(pageSize);
        var page = Math.Max(1, pageNumber);

        var tables = await _dynamic.ListAsync();
        var totalItems = tables.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)pageSize));
        page = Math.Min(page, totalPages);

        ViewData["Pagination"] = new PaginationViewModel
        {
            CurrentPage = page,
            PageSize = pageSize,
            TotalItems = totalItems,
            Page = "/CustomData/Index",
            RouteValues = new Dictionary<string, string?>
            {
                ["pageSize"] = pageSize.ToString()
            }
        };

        Data = tables
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();
        return Page();
    }



    /// <summary>GET /CustomData/ListJson</summary>
    public async Task<IActionResult> OnGetListJsonAsync()
    {
        if (!RequireAuthentication())
            return Unauthorized();

        var tables = await _dynamic.ListAsync();
        return Json(tables.Select(x => new
        {
            tableName = x.TableName,
            sheetName = x.SheetName,
            rowCount = x.RowCount
        }));
    }


    private static int NormalizePageSize(int pageSize) =>
        pageSize is 15 or 20 ? pageSize : 15;


    /// <summary>GET /CustomData/DataJson?table=</summary>
    public async Task<IActionResult> OnGetDataJsonAsync(string table)
    {
        if (!RequireAuthentication())
            return Unauthorized();

        try
        {
            var data = await _dynamic.ReadAsync(table);
            return Json(data);
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
    }
}
