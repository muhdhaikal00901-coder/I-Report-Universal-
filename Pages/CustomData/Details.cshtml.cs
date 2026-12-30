using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Models.Data;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.CustomData;

public sealed class DetailsModel : BasePageModel
{
    private readonly DynamicSheetImportService _dynamic;

    public DetailsModel(DynamicSheetImportService dynamic)
    {
        _dynamic = dynamic;
    }

    /// <summary>Everything the page shows.</summary>
    public DatasetData Data { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync(string? table, int pageNumber = 1, int pageSize = 15)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (string.IsNullOrWhiteSpace(table))
            return RedirectToPage("/CustomData/Index");

        try
        {
            pageSize = NormalizePageSize(pageSize);
            var page = Math.Max(1, pageNumber);

            var data = await _dynamic.ReadAsync(table);
            var metadata = (await _dynamic.ListAsync())
                .FirstOrDefault(x => x.TableName.Equals(table, StringComparison.OrdinalIgnoreCase));

            ViewData["TableName"] = table;
            ViewData["SheetName"] = metadata?.SheetName ?? table;
            ViewData["RowCount"] = metadata?.RowCount ?? data.Rows.Count;

            var totalItems = data.Rows.Count;
            var totalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)pageSize));
            page = Math.Min(page, totalPages);

            data.Rows = data.Rows
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            ViewData["Pagination"] = new PaginationViewModel
            {
                CurrentPage = page,
                PageSize = pageSize,
                TotalItems = totalItems,
                Page = "/CustomData/Details",
                RouteValues = new Dictionary<string, string?>
                {
                    ["table"] = table,
                    ["pageSize"] = pageSize.ToString()
                }
            };

            Data = data;
            return Page();
        }
        catch (InvalidOperationException)
        {
            TempData["Error"] = "The selected custom sheet no longer exists.";
            return RedirectToPage("/CustomData/Index");
        }
    }


    private static int NormalizePageSize(int pageSize) =>
        pageSize is 15 or 20 ? pageSize : 15;
}
