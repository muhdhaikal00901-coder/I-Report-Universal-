using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Pages.DataFlow;

public class IndexModel : BasePageModel
{
    private readonly DataCatalogService _catalog;

    public IndexModel(DataCatalogService catalog)
    {
        _catalog = catalog;
    }

    public List<DatasetInfo> Datasets { get; private set; } = [];

    // Show the page.
    public async Task<IActionResult> OnGetAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        // DataFlow starts empty. It never uses hard-coded/demo Sales or Targets data.
        // Dataset choices come directly from the application's SQL-backed catalog.
        Datasets = await _catalog.ListAsync();
        return Page();
    }

    // Return one dataset as JSON (called by the page JS).
    public async Task<IActionResult> OnGetDatasetAsync(string key)
    {
        if (!RequireAuthentication())
            return Unauthorized();

        if (string.IsNullOrWhiteSpace(key))
            return BadRequest(new { message = "Dataset key is required." });

        var dataset = await _catalog.ReadAsync(key.Trim());
        if (dataset is null)
            return NotFound(new { message = "Dataset was not found in the SQL data catalog." });

        return new JsonResult(new
        {
            key = key.Trim(),
            headers = dataset.Headers,
            rows = dataset.Rows
        });
    }
}
