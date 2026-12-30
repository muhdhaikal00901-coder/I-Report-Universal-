using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Api;

// JSON API used by the chart/data-explorer JavaScript. Every action returns JSON,
// so an unauthenticated caller gets 401 instead of a redirect to the login page.
// URL pattern (see MapControllerRoute in Program.cs): /ChartData/{Action}
public sealed class ChartDataController : BaseController
{
    // _catalog   : lists / reads imported tables (DataCatalogService)
    // _workbooks : lists imported Excel workbooks and their sheets (WorkbookCatalogService)
    private readonly DataCatalogService _catalog;
    private readonly WorkbookCatalogService _workbooks;
    private readonly ILogger<ChartDataController> _logger;

    public ChartDataController(DataCatalogService catalog, WorkbookCatalogService workbooks, ILogger<ChartDataController> logger)
    {
        _catalog = catalog;
        _workbooks = workbooks;
        _logger = logger;
    }

    [HttpGet]
    // GET /ChartData/ListJson - all datasets (tables) available for charting.
    public async Task<IActionResult> ListJson()
    {
        if (!RequireAuthentication())
            return Unauthorized();

        return Json(await _catalog.ListAsync());
    }

    [HttpGet]
    // GET /ChartData/WorkbooksJson - names of every imported Excel workbook.
    // On error returns HTTP 500 with a plain message; the exception goes to the server log.
    public async Task<IActionResult> WorkbooksJson()
    {
        if (!RequireAuthentication())
            return Unauthorized();

        try
        {
            return Json(await _workbooks.ListWorkbooksAsync());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unable to load the list of Excel workbooks.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { message = "Unable to load the list of Excel workbooks." });
        }
    }

    [HttpGet]
    // GET /ChartData/SheetsJson?workbook=NAME - worksheets inside one workbook.
    // If none are found, returns a message + diagnostic text instead of an empty list.
    public async Task<IActionResult> SheetsJson(string workbook)
    {
        if (!RequireAuthentication())
            return Unauthorized();

        if (string.IsNullOrWhiteSpace(workbook))
            return BadRequest();

        try
        {
            var sheets = await _workbooks.ListSheetsAsync(workbook);

            if (sheets.Count == 0)
            {
                var diagnostic = await _workbooks.DiagnoseEmptySheetsAsync(workbook);
                return Json(new
                {
                    message = "No worksheets were found in the selected Excel file.",
                    detail = diagnostic,
                    sheets = Array.Empty<SheetOption>()
                });
            }

            return Json(sheets);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unable to load worksheets for workbook {Workbook}", workbook);
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { message = "Unable to load worksheets for the selected Excel file." });
        }
    }

    [HttpGet]
    // GET /ChartData/DataJson?key=DATASET_KEY - rows and columns of one dataset.
    //
    // key also accepts a comma-separated list, which returns the datasets
    // stacked into one table with a "Dataset" column naming each row's
    // source - the same read the saved visual performs, so the builder's
    // preview shows what the dashboard will show. Dataset keys are SQL table
    // names and never contain a comma, so splitting on it is safe.
    //
    // 404 when none of the keys is known.
    public async Task<IActionResult> DataJson(string key)
    {
        if (!RequireAuthentication())
            return Unauthorized();

        if (string.IsNullOrWhiteSpace(key))
            return BadRequest();

        var keys = key.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .ToList();

        if (keys.Count == 0)
            return BadRequest();

        var data = await _catalog.ReadManyAsync(keys);
        return data is null ? NotFound() : Json(data);
    }
}
