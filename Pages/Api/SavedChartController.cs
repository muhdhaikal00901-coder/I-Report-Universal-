using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models;
using MIS.KPI.Models.Reports;

namespace MIS.KPI.Pages.Api;

// Saves / deletes chart configurations made in Pages/Dashboard/ChartBuilder.
// Posts come from HTML forms (hence the anti-forgery token and the redirects back to the page).
public sealed class SavedChartController : BaseController
{
    private readonly AppDbContext _db;
    private readonly LogService _logs;

    public SavedChartController(AppDbContext db, LogService logs)
    {
        _db = db;
        _logs = logs;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    // Validates and stores a chart definition, then returns to the Chart Builder.
    // Only bar/line/pie/doughnut/scatter are accepted; anything else becomes 'bar'.
    // Y fields are de-duplicated and stored as a comma-separated string (YFieldsCsv).
    public async Task<IActionResult> Save(
        string pageKey,
        string title,
        string chartType,
        string xField,
        string yFieldsCsv,
        string datasetKey)
    {
        if (!RequireAuthentication())
            return LoginRequired();

        if (string.IsNullOrWhiteSpace(title) ||
            string.IsNullOrWhiteSpace(datasetKey) ||
            string.IsNullOrWhiteSpace(xField) ||
            string.IsNullOrWhiteSpace(yFieldsCsv))
        {
            TempData["Error"] = "A dataset, chart title, X-axis field and at least one value field are required.";
            return RedirectToPage("/Dashboard/ChartBuilder", new { pageKey });
        }

        // Whitelist of chart types (must match what Chart.js rendering supports).
        var allowedTypes = new[] { "bar", "line", "pie", "doughnut", "scatter" };
        var normalizedType = (chartType ?? "bar").Trim().ToLowerInvariant();
        if (!allowedTypes.Contains(normalizedType))
            normalizedType = "bar";

        _db.SavedCharts.Add(new SavedChartEntity
        {
            PageKey = string.IsNullOrWhiteSpace(pageKey) ? "Dashboard" : pageKey.Trim(),
            Title = title.Trim(),
            ChartType = normalizedType,
            DatasetKey = datasetKey.Trim(),
            XField = xField.Trim(),
            YFieldsCsv = string.Join(",",
                (yFieldsCsv ?? "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)),
            CreatedBy = CurrentUser,
            CreatedAtUtc = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        _logs.Add(CurrentUser, "SaveChart", title);
        TempData["Success"] = "Chart configuration saved.";

        return RedirectToPage("/Dashboard/ChartBuilder", new { pageKey });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    // Deletes a saved chart. Allowed for Admin or the user who created it.
    public async Task<IActionResult> Delete(int id, string pageKey)
    {
        if (!RequireAuthentication())
            return LoginRequired();

        var chart = await _db.SavedCharts.FindAsync(id);
        if (chart is not null)
        {
            if (!IsAdmin &&
                !chart.CreatedBy.Equals(CurrentUser, StringComparison.OrdinalIgnoreCase))
            {
                return StatusCode(StatusCodes.Status403Forbidden);
            }

            _db.SavedCharts.Remove(chart);
            await _db.SaveChangesAsync();
            _logs.Add(CurrentUser, "DeleteChart", chart.Title);
        }

        return RedirectToPage("/Dashboard/ChartBuilder", new { pageKey });
    }
}
