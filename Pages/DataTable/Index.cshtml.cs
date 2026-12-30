using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Models.Dashboard;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Pages.DataTable;

public sealed class IndexModel : BasePageModel
{
    private readonly DataCatalogService _catalog;
    private readonly CalculatedFieldService _formulas;

    public IndexModel(DataCatalogService catalog, CalculatedFieldService formulas)
    {
        _catalog = catalog;
        _formulas = formulas;
    }

    /// <summary>Everything the Browse tab shows.</summary>
    public DataTableViewModel Data { get; private set; } = new();

    // --- Tabs ---------------------------------------------------------

    /// <summary>"browse" or "formulas".</summary>
    public string Tab { get; private set; } = "browse";

    // --- Formulas tab -------------------------------------------------

    /// <summary>Every dataset, for the formula dataset picker.</summary>
    public List<DatasetInfo> Datasets { get; private set; } = new();

    /// <summary>Dataset the formula tab is working on.</summary>
    public string FormulaDatasetKey { get; private set; } = "";

    public string FormulaDatasetLabel { get; private set; } = "";

    /// <summary>
    /// Columns a formula can read. This comes back from ReadAsync, so it
    /// already includes the formulas saved earlier on this dataset - which is
    /// what lets one formula build on another.
    /// </summary>
    public List<string> FormulaColumns { get; private set; } = new();

    public List<CalculatedFieldEntity> Formulas { get; private set; } = new();

    /// <summary>Saved visuals reading each formula, keyed by formula id.</summary>
    public Dictionary<int, List<CalculatedFieldUsage>> Usage { get; private set; } = new();

    /// <summary>Formulas per dataset, for the counts beside each dataset.</summary>
    public Dictionary<string, int> FormulaCounts { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public CalculatedFieldEntity? Editing { get; private set; }

    public CalculatedFieldExpression EditingExpression { get; private set; } = new();

    /// <summary>Only Admin and PIC may create or change a formula.</summary>
    public bool CanManageFormulas => IsAdmin || IsPic;

    // ------------------------------------------------------------------
    // GET
    // ------------------------------------------------------------------

    public async Task<IActionResult> OnGetAsync(
        string? table,
        string? tab,
        string? formulaDataset,
        int? editFormulaId,
        int pageNumber = 1,
        int pageSize = 50)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        Tab = string.Equals(tab, "formulas", StringComparison.OrdinalIgnoreCase)
            ? "formulas"
            : "browse";

        pageSize = NormalizePageSize(pageSize);
        var page = Math.Max(1, pageNumber);
        var tables = await _catalog.ListAsync();
        var model = new DataTableViewModel { Tables = tables };

        Datasets = tables;
        FormulaCounts = await _formulas.CountsByDatasetAsync();

        if (!string.IsNullOrWhiteSpace(table))
        {
            var selected = tables.FirstOrDefault(x =>
                x.Key.Equals(table, StringComparison.OrdinalIgnoreCase));

            if (selected is not null)
            {
                var data = await _catalog.ReadAsync(selected.Key);

                if (data is not null)
                {
                    var totalItems = data.Rows.Count;
                    var totalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)pageSize));
                    page = Math.Min(page, totalPages);

                    model.SelectedKey = selected.Key;
                    model.SelectedLabel = selected.Label;
                    model.Headers = data.Headers;
                    model.Rows = data.Rows
                        .Skip((page - 1) * pageSize)
                        .Take(pageSize)
                        .ToList();

                    ViewData["DataPagination"] = new PaginationViewModel
                    {
                        CurrentPage = page,
                        PageSize = pageSize,
                        TotalItems = totalItems,
                        Page = "/DataTable/Index",
                        RouteValues = new Dictionary<string, string?>
                        {
                            ["table"] = selected.Key,
                            ["tab"] = "browse",
                            ["pageSize"] = pageSize.ToString()
                        }
                    };
                }
            }
        }

        Data = model;

        if (Tab == "formulas")
            await LoadFormulaTabAsync(formulaDataset ?? table, editFormulaId);

        return Page();
    }

    /// <summary>
    /// Fills the formula tab. The dataset is read in full here because the
    /// builder needs its real column names - there is no cheaper way to get
    /// the header list, and the Browse tab does the same read.
    /// </summary>
    private async Task LoadFormulaTabAsync(string? datasetKey, int? editFormulaId)
    {
        if (editFormulaId.HasValue)
        {
            Editing = await _formulas.GetAsync(editFormulaId.Value);

            if (Editing is not null)
            {
                datasetKey = Editing.DatasetKey;
                EditingExpression =
                    CalculatedFieldExpression.FromJson(Editing.ExpressionJson) ?? new();
            }
        }

        if (string.IsNullOrWhiteSpace(datasetKey)) return;

        var dataset = Datasets.FirstOrDefault(x =>
            x.Key.Equals(datasetKey, StringComparison.OrdinalIgnoreCase));

        if (dataset is null) return;

        FormulaDatasetKey = dataset.Key;
        FormulaDatasetLabel = dataset.Label;

        var data = await _catalog.ReadAsync(dataset.Key);
        FormulaColumns = data?.Headers ?? [];

        Formulas = await _formulas.ForDatasetAsync(dataset.Key);

        foreach (var formula in Formulas)
            Usage[formula.Id] = await _formulas.UsageAsync(formula);
    }

    // ------------------------------------------------------------------
    // POST - save
    // ------------------------------------------------------------------

    public async Task<IActionResult> OnPostSaveFormulaAsync(
        int? id,
        string datasetKey,
        string name,
        string? description,
        string? unit,
        int decimals,
        bool blankAsZero,
        bool isActive,
        string? firstKind,
        string? firstField,
        string? firstNumber,
        string[]? stepOperator,
        string[]? stepKind,
        string[]? stepField,
        string[]? stepNumber)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!CanManageFormulas)
        {
            TempData["Error"] = "Only Admin and PIC accounts can change formulas.";
            return RedirectToFormulas(datasetKey);
        }

        var dataset = await _catalog.ReadAsync((datasetKey ?? "").Trim());

        if (dataset is null)
        {
            TempData["Error"] = "Choose a dataset that still exists.";
            return RedirectToFormulas(datasetKey);
        }

        var expression = BuildExpression(
            firstKind, firstField, firstNumber,
            stepOperator, stepKind, stepField, stepNumber);

        // Headers from ReadAsync include calculated columns, so strip the one
        // being edited before the name-collision check - otherwise saving a
        // formula without renaming it would collide with itself.
        var editing = id.HasValue ? await _formulas.GetAsync(id.Value) : null;

        var headers = dataset.Headers
            .Where(h => editing is null ||
                        !h.Equals(editing.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var (ok, message) = await _formulas.SaveAsync(
            id,
            datasetKey??"",
            name,
            description ?? "",
            expression,
            unit ?? "",
            decimals,
            blankAsZero,
            isActive,
            headers,
            CurrentUser);

        TempData[ok ? "Success" : "Error"] = message;

        return RedirectToFormulas(datasetKey);
    }

    // ------------------------------------------------------------------
    // POST - delete
    // ------------------------------------------------------------------

    public async Task<IActionResult> OnPostDeleteFormulaAsync(int id, string? datasetKey)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!CanManageFormulas)
        {
            TempData["Error"] = "Only Admin and PIC accounts can change formulas.";
            return RedirectToFormulas(datasetKey);
        }

        var (ok, message) = await _formulas.DeleteAsync(id);
        TempData[ok ? "Success" : "Error"] = message;

        return RedirectToFormulas(datasetKey);
    }

    // ------------------------------------------------------------------
    // POST - preview (fetch)
    // ------------------------------------------------------------------

    /// <summary>
    /// Runs the formula over the first rows and returns the result as JSON.
    ///
    /// Evaluated on the server, by the same code that will fill the column for
    /// real, rather than re-implemented in JavaScript. Two evaluators drift,
    /// and a preview that disagrees with the saved column is worse than no
    /// preview at all.
    /// </summary>
    public async Task<IActionResult> OnPostPreviewFormulaAsync(
        string datasetKey,
        string? name,
        int decimals,
        bool blankAsZero,
        string? firstKind,
        string? firstField,
        string? firstNumber,
        string[]? stepOperator,
        string[]? stepKind,
        string[]? stepField,
        string[]? stepNumber)
    {
        if (!IsAuthenticated) return Unauthorized();

        var dataset = await _catalog.ReadAsync((datasetKey ?? "").Trim());

        if (dataset is null)
            return Json(new { ok = false, message = "That dataset could not be read." });

        var expression = BuildExpression(
            firstKind, firstField, firstNumber,
            stepOperator, stepKind, stepField, stepNumber);

        var columns = expression.ReferencedFields()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();

        var places = Math.Clamp(decimals, 0, 6);
        var label = string.IsNullOrWhiteSpace(name) ? "Result" : name.Trim();

        const int sampleSize = 8;
        var sample = new List<Dictionary<string, string>>();
        var blanks = 0;

        foreach (var row in dataset.Rows)
        {
            var value = expression.Evaluate(row, blankAsZero);
            if (value is null) blanks++;

            if (sample.Count < sampleSize)
            {
                var preview = columns.ToDictionary(
                    column => column,
                    column => row.FirstOrDefault(x =>
                        x.Key.Equals(column, StringComparison.OrdinalIgnoreCase)).Value ?? "");

                preview[label] = value is null
                    ? ""
                    : Math.Round(value.Value, places).ToString(CultureInfo.InvariantCulture);

                sample.Add(preview);
            }
        }

        return Json(new
        {
            ok = true,
            formula = expression.Describe(),
            resultColumn = label,
            columns,
            rows = sample,
            totalRows = dataset.Rows.Count,
            blankRows = blanks
        });
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>
    /// Turns the posted form arrays back into an expression. The arrays are
    /// positional - stepOperator[2] goes with stepKind[2] - so a short array
    /// ends the chain rather than throwing.
    /// </summary>
    private static CalculatedFieldExpression BuildExpression(
        string? firstKind,
        string? firstField,
        string? firstNumber,
        string[]? stepOperator,
        string[]? stepKind,
        string[]? stepField,
        string[]? stepNumber)
    {
        var expression = new CalculatedFieldExpression
        {
            First = MakeOperand(firstKind, firstField, firstNumber)
        };

        var count = stepOperator?.Length ?? 0;

        for (var index = 0; index < count; index++)
        {
            var op = stepOperator![index];
            if (string.IsNullOrWhiteSpace(op)) continue;

            var operand = MakeOperand(
                At(stepKind, index),
                At(stepField, index),
                At(stepNumber, index));

            // A step with no operand would silently blank every row. Dropping
            // it keeps a half-filled row in the builder from wiping the column.
            if (!operand.IsNumber && string.IsNullOrWhiteSpace(operand.Field))
                continue;

            expression.Steps.Add(new CalculatedFieldStep
            {
                Operator = op.Trim().ToLowerInvariant(),
                Operand = operand
            });
        }

        return expression;
    }

    private static CalculatedFieldOperand MakeOperand(string? kind, string? field, string? number)
    {
        var isNumber = string.Equals(kind, "number", StringComparison.OrdinalIgnoreCase);

        double parsed = 0;
        if (isNumber)
            CalculatedFieldExpression.TryParseNumber(number, out parsed);

        return new CalculatedFieldOperand
        {
            Kind = isNumber ? "number" : "field",
            Field = isNumber ? "" : (field ?? "").Trim(),
            Number = parsed
        };
    }

    private static string? At(string[]? values, int index) =>
        values is not null && index < values.Length ? values[index] : null;

    private IActionResult RedirectToFormulas(string? datasetKey) =>
        RedirectToPage("/DataTable/Index", new
        {
            tab = "formulas",
            formulaDataset = datasetKey
        });

    private static int NormalizePageSize(int pageSize) =>
        pageSize is 15 or 20 or 50 or 100 ? pageSize : 50;
}
