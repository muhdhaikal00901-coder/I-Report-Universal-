using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.DashboardWidget;

/// <summary>
/// Self-service visual designer. URL: /DashboardWidget/Builder
/// Handlers: Save, Delete, Move (POST forms) and Data (GET, JSON).
/// </summary>
public sealed class BuilderModel : BasePageModel
{
    private readonly AppDbContext _db;
    private readonly DataCatalogService _catalog;
    private readonly DashboardWidgetService _widgets;
    private readonly LogService _logs;

    public BuilderModel(
        AppDbContext db,
        DataCatalogService catalog,
        DashboardWidgetService widgets,
        LogService logs)
    {
        _db = db;
        _catalog = catalog;
        _widgets = widgets;
        _logs = logs;
    }

    /// <summary>Everything the page shows.</summary>
    public DashboardDesignerViewModel Data { get; private set; } = new();

    private static readonly List<DashboardPageOption> AvailablePages =
[
    new() { Key = "Dashboard", Name = "Main Dashboard" },
    new() { Key = "ItPerformance", Name = "IT Performance" },
    new() { Key = "ItProject", Name = "IT Project" },
    new() { Key = "Cybersecurity", Name = "Cybersecurity" },
    new() { Key = "Sustainable", Name = "Sustainable" },
    new() { Key = "Safety", Name = "Safety" },
    new() { Key = "ManagementCommittee", Name = "Management Committee" }
];

    private static List<string> ParsePageKeys(string? csv, string? fallback)
    {
        var values = (csv ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => AvailablePages.Any(p =>
                p.Key.Equals(x, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (values.Count == 0 && !string.IsNullOrWhiteSpace(fallback))
            values.Add(fallback.Trim());

        return values;
    }


    // Show the page.
    public async Task<IActionResult> OnGetAsync(
        string? pageKey,
        int? editId,
        int pageNumber = 1,
        int pageSize = 15)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        var key = string.IsNullOrWhiteSpace(pageKey)
            ? "Dashboard"
            : pageKey.Trim();

        DashboardWidgetEntity? editing = null;

        var editingPageKeys = editing is null
            ? new List<string> { key }
            : ParsePageKeys(editing.PageKeysCsv, editing.PageKey);

        if (editId.HasValue)
        {
            editing = await _db.DashboardWidgets.FindAsync(editId.Value);

            if (editing is null ||
                (!IsAdmin &&
                 !editing.OwnerUserName.Equals(
                     CurrentUser,
                     StringComparison.OrdinalIgnoreCase)))
            {
                TempData["Error"] = "You can only edit your own visuals.";
                editing = null;
            }
        }

        pageSize = NormalizePageSize(pageSize);
        var page = Math.Max(1, pageNumber);

        var allWidgets = await _widgets.GetWidgetsAsync(
            key,
            CurrentUser,
            IsAdmin);

        var totalItems = allWidgets.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)pageSize));
        page = Math.Min(page, totalPages);

        var visibleWidgets = allWidgets
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        ViewData["Pagination"] = new PaginationViewModel
        {
            CurrentPage = page,
            PageSize = pageSize,
            TotalItems = totalItems,
            Page = "/DashboardWidget/Builder",
            RouteValues = new Dictionary<string, string?>
            {
                ["pageKey"] = key,
                ["editId"] = editId?.ToString(),
                ["pageSize"] = pageSize.ToString()
            }
        };

        Data = new DashboardDesignerViewModel
        {
            PageKey = key,
            AvailablePages = AvailablePages,
            EditingPageKeys = editingPageKeys,
            EditingId = editing?.Id,
            EditingWidget = editing,
            Datasets = await _catalog.ListAsync(),
            Widgets = visibleWidgets
        };
        return Page();
    }

    // Save the form and redirect back.
    public async Task<IActionResult> OnPostSaveAsync(
        int? id,
        string pageKey,
        string[]? pageKeys,
        string title,
        string widgetType,
        string datasetKey,
        string[]? datasetKeys,
        string xField,
        string yFieldsCsv,
        string? valueFieldsJson,
        string? legendField,
        string aggregation,
        string filterField,
        string filterOperator,
        string filterValue,
        int topN,
        int width,
        bool isShared)
    {

        var key = string.IsNullOrWhiteSpace(pageKey)
            ? "Dashboard"
            : pageKey.Trim();

        var selectedPageKeys = ParsePageKeys(
            pageKeys is null ? null : string.Join(",", pageKeys),
            key);

        if (selectedPageKeys.Count == 0)
        {
            TempData["Error"] = "Select at least one dashboard page.";

            return RedirectToPage(
                "/DashboardWidget/Builder",
                new { pageKey = key });
        }

        var denied = CheckAccess();
        if (denied is not null) return denied;

        // One visual, as many datasets as were ticked. They are read stacked
        // (see DataCatalogService.ReadManyAsync), so the field pickers below
        // validate against the UNION of their columns - a column that exists
        // in only one of the chosen sheets is still a legitimate choice.
        var selectedDatasetKeys = DashboardWidgetEntity.ParseDatasetKeys(
            datasetKeys is null ? null : string.Join(",", datasetKeys),
            datasetKey);

        if (selectedDatasetKeys.Count == 0)
        {
            TempData["Error"] = "Please select at least one dataset.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        var datasetKeysCsv = string.Join(",", selectedDatasetKeys);

        // The column is nvarchar(2000). Truncating silently would save a
        // visual that reads fewer datasets than the screen said it would.
        if (datasetKeysCsv.Length > 2000)
        {
            TempData["Error"] =
                $"That is too many datasets for one visual ({selectedDatasetKeys.Count}). " +
                "Remove a few and save again.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        var dataset = await _catalog.ReadManyAsync(selectedDatasetKeys);

        if (dataset is null)
        {
            TempData["Error"] = "Please select a valid dataset.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        var type = NormalizeWidgetType(widgetType);
        var spec = VisualTypeSpec.For(type);

        if (string.IsNullOrWhiteSpace(title))
            title = "New Visual";

        // Both rules now come from VisualTypeSpec, which the page's JavaScript
        // reads as well. They used to disagree: the browser demanded a first
        // column for a data table and this method did not, so a perfectly valid
        // table was blocked before it ever reached the server.
        if (spec.RequireGroup && string.IsNullOrWhiteSpace(xField))
        {
            TempData["Error"] = $"{spec.Name}: choose a {spec.GroupLabel.ToLowerInvariant()}.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        var availableFields = dataset.Headers
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The Values well posts valueFieldsJson; yFieldsCsv is still posted
        // alongside it and is what older code and the saved row's own
        // YFieldsCsv column read, so the two are kept in step here rather than
        // one being quietly authoritative.
        var valueFields = WidgetValueField.Parse(valueFieldsJson);

        if (valueFields.Count == 0)
        {
            valueFields = [.. (yFieldsCsv ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(field => new WidgetValueField
                {
                    Field = field,
                    Aggregate = WidgetValueField.Normalise(aggregation)
                })];
        }

        var selectedYFields = valueFields.Select(x => x.Field).ToList();

        if (spec.RequireValue && selectedYFields.Count == 0)
        {
            TempData["Error"] = $"{spec.Name}: choose a {spec.ValueLabel.ToLowerInvariant()}.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        // A pie, doughnut or card draws ONE measure. Storing the extra columns
        // would record something the screen never showed, so they are dropped
        // here rather than kept and ignored at render time.
        var droppedValueFields = 0;
        if (!spec.MultipleValues && selectedYFields.Count > 1)
        {
            droppedValueFields = selectedYFields.Count - 1;
            selectedYFields = [selectedYFields[0]];
            valueFields = [valueFields[0]];
        }

        if (!string.IsNullOrWhiteSpace(xField) && !availableFields.Contains(xField.Trim()))
        {
            TempData["Error"] = "The selected X-axis field is not available in this dataset.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        var invalidYField = selectedYFields.FirstOrDefault(field => !availableFields.Contains(field));
        if (invalidYField is not null)
        {
            TempData["Error"] = $"The selected value field '{invalidYField}' is not available in this dataset.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        var legend = spec.AllowLegend ? (legendField ?? "").Trim() : "";

        if (!string.IsNullOrWhiteSpace(legend) && !availableFields.Contains(legend))
        {
            TempData["Error"] = $"The selected legend field '{legend}' is not available in this dataset.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        if (!string.IsNullOrWhiteSpace(filterField) && !availableFields.Contains(filterField.Trim()))
        {
            TempData["Error"] = "The selected filter field is not available in this dataset.";
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
        }

        width = Math.Clamp(width, 1, 4);
        topN = Math.Clamp(topN, 0, 1000);

        DashboardWidgetEntity? widget = null;

        if (id.HasValue)
        {
            widget = await _db.DashboardWidgets.FindAsync(id.Value);

            if (widget is null)
            {
                TempData["Error"] = "The visual no longer exists.";
                return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
            }

            if (!IsAdmin &&
                !widget.OwnerUserName.Equals(
                    CurrentUser,
                    StringComparison.OrdinalIgnoreCase))
            {
                return StatusCode(StatusCodes.Status403Forbidden);
            }
        }

        if (widget is null)
        {
            var nextOrder = await _db.DashboardWidgets
                .Where(x => x.PageKey == key)
                .Select(x => (int?)x.DisplayOrder)
                .MaxAsync() ?? 0;

            widget = new DashboardWidgetEntity
            {
                PageKey = key,
                OwnerUserName = CurrentUser,
                DisplayOrder = nextOrder + 1,
                CreatedAtUtc = DateTime.UtcNow
            };

            _db.DashboardWidgets.Add(widget);
        }

        widget.PageKey = key;
        widget.PageKeysCsv = string.Join(",", selectedPageKeys);
        widget.Title = title.Trim();
        widget.WidgetType = type;
        // The first key stays in DatasetKey on its own: the calculated-field
        // lookups and everything written before multi-dataset visuals read
        // that column and would see an unparseable list if the CSV went there.
        widget.DatasetKey = selectedDatasetKeys[0];
        widget.DatasetKeysCsv = datasetKeysCsv;
        // A type with no grouping keeps no grouping column. Leaving a stale
        // XField behind means switching a chart to a card and back silently
        // restores a field the user never re-picked.
        widget.XField = spec.ShowGroup ? (xField?.Trim() ?? "") : "";
        widget.YFieldsCsv = string.Join(",", selectedYFields);
        widget.ValueFieldsJson = WidgetValueField.ToJson(valueFields);
        widget.LegendField = legend;
        // Still written. A visual saved now and opened by code that predates
        // the Values well must not lose its summarisation, so the first
        // field's aggregation stands in for the old single value.
        widget.Aggregation = valueFields.Count > 0
            ? valueFields[0].Aggregate
            : NormalizeAggregation(aggregation);
        widget.FilterField = filterField?.Trim() ?? "";
        widget.FilterOperator = NormalizeFilterOperator(filterOperator);
        widget.FilterValue = filterValue?.Trim() ?? "";
        widget.TopN = topN;
        widget.Width = width;
        widget.IsShared = isShared;
        widget.UpdatedAtUtc = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        if (droppedValueFields > 0)
        {
            TempData["Success"] =
                $"Saved. {spec.Name} shows one measure, so {droppedValueFields} extra " +
                $"{(droppedValueFields == 1 ? "column was" : "columns were")} not kept.";
        }

        _logs.Add(
            CurrentUser,
            id.HasValue ? "UpdateVisual" : "CreateVisual",
            widget.Title);

        TempData["Success"] =
            id.HasValue
                ? "Visual updated successfully."
                : "Visual added to your dashboard.";

        return RedirectToPage("/DashboardWidget/Builder", new { pageKey = key });
    }

    // Delete the item and redirect back.
    public async Task<IActionResult> OnPostDeleteAsync(
        int id,
        string pageKey)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        var widget = await _db.DashboardWidgets.FindAsync(id);

        if (widget is null)
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey });

        if (!IsAdmin &&
            !widget.OwnerUserName.Equals(
                CurrentUser,
                StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        _db.DashboardWidgets.Remove(widget);
        await _db.SaveChangesAsync();

        _logs.Add(CurrentUser, "DeleteVisual", widget.Title);

        TempData["Success"] = "Visual removed from the dashboard.";

        return RedirectToPage("/DashboardWidget/Builder", new { pageKey });
    }

    // Reorder the item up/down.
    public async Task<IActionResult> OnPostMoveAsync(
        int id,
        string pageKey,
        string direction)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        var widget = await _db.DashboardWidgets.FindAsync(id);

        if (widget is null)
            return RedirectToPage("/DashboardWidget/Builder", new { pageKey });

        if (!IsAdmin &&
            !widget.OwnerUserName.Equals(
                CurrentUser,
                StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var widgets = await _db.DashboardWidgets
            .Where(x => x.PageKey == widget.PageKey)
            .OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.Id)
            .ToListAsync();

        var index = widgets.FindIndex(x => x.Id == widget.Id);

        if (direction.Equals("up", StringComparison.OrdinalIgnoreCase) &&
            index > 0)
        {
            SwapOrder(widget, widgets[index - 1]);
        }

        if (direction.Equals("down", StringComparison.OrdinalIgnoreCase) &&
            index >= 0 &&
            index < widgets.Count - 1)
        {
            SwapOrder(widget, widgets[index + 1]);
        }

        await _db.SaveChangesAsync();

        return RedirectToPage("/DashboardWidget/Builder", new { pageKey });
    }

    // Return one widget as JSON (for live preview).
    public async Task<IActionResult> OnGetDataAsync(int id)
    {
        if (!RequireAuthentication())
            return Unauthorized();

        var widget = await _db.DashboardWidgets
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        if (widget is null)
            return NotFound();

        var visible = widget.IsShared ||
                      IsAdmin ||
                      widget.OwnerUserName.Equals(
                          CurrentUser,
                          StringComparison.OrdinalIgnoreCase);

        if (!visible)
            return StatusCode(StatusCodes.Status403Forbidden);

        try
        {
            var data = await _widgets.BuildAsync(widget);

            return Json(new
            {
                widget = new
                {
                    data.Widget.Id,
                    data.Widget.Title,
                    data.Widget.WidgetType
                },
                data.Headers,
                data.Rows,
                data.Labels,
                data.Series,
                data.CardValue,
                data.CardLabel
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    private static void SwapOrder(
        DashboardWidgetEntity first,
        DashboardWidgetEntity second)
    {
        (first.DisplayOrder, second.DisplayOrder) =
            (second.DisplayOrder, first.DisplayOrder);
    }

    // Delegates to VisualTypeSpec so the set of known types is defined once.
    // A type added there is understood here without a second edit.
    private static string NormalizeWidgetType(string? value) =>
        VisualTypeSpec.Normalise(value);

    private static string NormalizeAggregation(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "average" => "average",
            "avg" => "average",
            "count" => "count",
            "min" => "min",
            "max" => "max",
            _ => "sum"
        };
    }

    private static string NormalizeFilterOperator(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "equals" => "equals",
            ">" => ">",
            ">=" => ">=",
            "<" => "<",
            "<=" => "<=",
            _ => "contains"
        };
    }
    private static int NormalizePageSize(int pageSize) =>
        pageSize is 15 or 20 ? pageSize : 15;

}
