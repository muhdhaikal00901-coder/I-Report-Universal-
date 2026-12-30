using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.Import;

/// <summary>
/// URL: /Import. Handlers keep the original URLs, e.g. /Import/Upload,
/// /Import/PreviewFile, /Import/Template.
/// </summary>
public sealed class IndexModel : BasePageModel
{
    private readonly ExcelImportService _import;
    private readonly DynamicSheetImportService _dynamic;
    private readonly SharePointSyncService _sharePoint;
    private readonly SharePointSyncState _syncState;
    private readonly IConfiguration _configuration;

    public IndexModel(
        ExcelImportService import,
        DynamicSheetImportService dynamic,
        SharePointSyncService sharePoint,
        SharePointSyncState syncState,
        IConfiguration configuration)
    {
        _import = import;
        _dynamic = dynamic;
        _sharePoint = sharePoint;
        _syncState = syncState;
        _configuration = configuration;
    }

    /// <summary>Everything the page shows.</summary>
    public ImportViewModel Data { get; private set; } = new();

    /// <summary>Last link pasted in the SharePoint box, so it stays filled in.</summary>
    public string? LastPastedLink => _syncState.LastPastedLink;

    /// <summary>
    /// Every link saved so far. Only the most recent used to be shown, so a
    /// second or third workbook synced invisibly - it was being imported on
    /// every run with nothing on screen to say so, and no way to remove it.
    /// </summary>
    public List<string> SavedLinks => _syncState.SavedLinks ?? new List<string>();

    /// <summary>Whether to offer the delete buttons.</summary>
    public bool CanDeleteData => IsAdmin;

    // Show the page.
    public async Task<IActionResult> OnGetAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        await _sharePoint.LoadSavedLinksAsync();

        Data = new ImportViewModel
        {
            CustomTables = await _dynamic.ListAsync(),
            SharePointConfigured = _sharePoint.IsConfigured,
            AutoSyncMinutes = SharePointAutoSyncService.EffectiveMinutes(_configuration),
            NextAutoSyncUtc = _syncState.Snapshot().NextAutoRunUtc,
            LastSyncUtc = _syncState.Snapshot().LastAttemptUtc,
            LastSyncMessage = _syncState.Snapshot().Message,
            LastSyncFailed = _syncState.Snapshot().Failed
        };

        return Page();
    }

    /// <summary>
    /// Full-page "Transform Data" editor, navigated to from the pre-import
    /// Navigator dialog's Transform Data button. The staged workbook and
    /// current sheet/column selection travel client-side (IndexedDB, see
    /// import-transform-storage.js) since they haven't been uploaded yet -
    /// this action just renders the page shell.
    /// </summary>


    /// <summary>POST /Import/Upload</summary>
    public async Task<IActionResult> OnPostUploadAsync(IFormFile? uploadFile, string[]? includeSheets, string? excludeColumnsJson)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!CanManageData)
            return AdminRequired();

        var model = await BuildModelAsync();

        try
        {
            if (uploadFile is null || uploadFile.Length == 0)
                throw new InvalidOperationException("Please select an Excel workbook.");

            var excludedColumnsBySheet = ParseExcludedColumns(excludeColumnsJson);

            await using var stream = uploadFile.OpenReadStream();
            var result = await _import.ImportAsync(stream, uploadFile.FileName, includeSheets, excludedColumnsBySheet);

            model.Message = $"Imported {result.Rows} rows from {uploadFile.FileName}.";

            if (result.Warnings.Count > 0)
                model.Message += " " + string.Join(" ", result.Warnings);
        }
        catch (Exception ex)
        {
            model.Message = ex.Message;
            model.IsError = true;
        }

        model.CustomTables = await _dynamic.ListAsync();
        Data = model;
        return Page();
    }

    /// <summary>
    /// Reads the selected workbook (without importing anything yet) so the UI can show a
    /// Power-Query-Navigator-style preview dialog - sheet list plus a data sample - before
    /// the user confirms the import. Nothing is written to the database here.
    /// </summary>
    /// <summary>POST /Import/PreviewFile</summary>
    public async Task<IActionResult> OnPostPreviewFileAsync(IFormFile? uploadFile)
    {
        if (!RequireAuthentication())
            return Json(new ImportPreviewResult { Error = "Please log in to continue." });

        if (!CanManageData)
            return Json(new ImportPreviewResult { Error = "Administrator access is required for this action." });

        if (uploadFile is null || uploadFile.Length == 0)
            return Json(new ImportPreviewResult { Error = "Please select an Excel workbook." });

        const int previewRowLimit = 50;
        const int previewColumnLimit = 40;

        try
        {
            await using var upload = uploadFile.OpenReadStream();
            using var buffer = new MemoryStream();
            await upload.CopyToAsync(buffer);
            buffer.Position = 0;

            using var workbook = new XLWorkbook(buffer);
            var result = new ImportPreviewResult { FileName = uploadFile.FileName };

            foreach (var worksheet in workbook.Worksheets)
            {
                var usedRange = worksheet.RangeUsed();
                var usedRows = worksheet.RowsUsed().ToList();
                if (usedRange is null || usedRows.Count == 0)
                {
                    result.Sheets.Add(new ImportPreviewSheet { Name = worksheet.Name });
                    continue;
                }

                var firstColumn = usedRange.RangeAddress.FirstAddress.ColumnNumber;
                var lastColumnAvailable = usedRange.RangeAddress.LastAddress.ColumnNumber;
                var lastColumn = Math.Min(lastColumnAvailable, firstColumn + previewColumnLimit - 1);

                // Skip a title row, as the import itself does.
                var headerIndex = usedRows.Count > 1
                                  && usedRows[0].CellsUsed().Count() <= 1
                                  && usedRows[1].CellsUsed().Count() >= 2
                                  && worksheet.Name != "00_README" ? 1 : 0;
                var headerRow = usedRows[headerIndex];
                var columns = new List<string>();
                for (var column = firstColumn; column <= lastColumn; column++)
                {
                    var text = headerRow.Cell(column).GetString().Trim();
                    columns.Add(string.IsNullOrWhiteSpace(text) ? $"Column{column - firstColumn + 1}" : text);
                }

                var dataRows = usedRows.Skip(headerIndex + 1).ToList();
                var previewRows = new List<List<string>>();
                foreach (var row in dataRows.Take(previewRowLimit))
                {
                    var values = new List<string>();
                    for (var column = firstColumn; column <= lastColumn; column++)
                        values.Add(row.Cell(column).GetFormattedString());
                    previewRows.Add(values);
                }

                result.Sheets.Add(new ImportPreviewSheet
                {
                    Name = worksheet.Name,
                    RowCount = dataRows.Count,
                    ColumnCount = lastColumnAvailable - firstColumn + 1,
                    Truncated = lastColumnAvailable > lastColumn || dataRows.Count > previewRowLimit,
                    Recognized = ExcelImportService.KnownSheetNames.Contains(worksheet.Name.Trim()),
                    Columns = columns,
                    Rows = previewRows
                });
            }

            return Json(result);
        }
        catch (Exception ex)
        {
            return Json(new ImportPreviewResult { Error = "Could not read that workbook: " + ex.Message });
        }
    }

    /// <summary>
    /// Builds the same Navigator-style preview used before an import, but sourced
    /// from the datasets that are already imported, so the "Delete data" dialog can
    /// show a sheet list and data sample before the admin picks what to remove.
    /// Nothing is deleted here.
    /// </summary>
    /// <summary>GET /Import/PreviewExistingData</summary>
    public async Task<IActionResult> OnGetPreviewExistingDataAsync()
    {
        if (!RequireAuthentication())
            return Json(new ImportPreviewResult { Error = "Please log in to continue." });

        if (!IsAdmin)
            return Json(new ImportPreviewResult { Error = "Administrator access is required for this action." });

        const int previewRowLimit = 50;
        var result = new ImportPreviewResult { FileName = "Imported data" };

        var tables = await _dynamic.ListAsync();
        foreach (var table in tables)
        {
            try
            {
                var data = await _dynamic.ReadAsync(table.TableName, previewRowLimit);
                result.Sheets.Add(new ImportPreviewSheet
                {
                    Name = table.SheetName,
                    TableName = table.TableName,
                    RowCount = table.RowCount,
                    ColumnCount = data.Headers.Count,
                    Truncated = table.RowCount > previewRowLimit,
                    Recognized = false,
                    Columns = data.Headers,
                    Rows = data.Rows
                        .Select(row => data.Headers.Select(h => row.TryGetValue(h, out var v) ? v : "").ToList())
                        .ToList()
                });
            }
            catch (Exception)
            {
                // Skip a table that fails to read rather than failing the whole preview -
                // it will simply be omitted from the delete dialog.
            }
        }

        return Json(result);
    }

    /// <summary>
    /// Deletes the custom datasets the admin picked in the "Delete data" Navigator
    /// dialog. Called via fetch from the client, so it returns JSON rather than
    /// redirecting.
    /// </summary>
    /// <summary>POST /Import/DeleteSelected</summary>
    public async Task<IActionResult> OnPostDeleteSelectedAsync(string[]? tableNames)
    {
        if (!RequireAuthentication())
            return Json(new { error = "Please log in to continue." });

        if (!IsAdmin)
            return Json(new { error = "Administrator access is required for this action." });

        if (tableNames is null || tableNames.Length == 0)
            return Json(new { error = "Select at least one dataset to delete." });

        var deleted = new List<string>();
        var failed = new List<string>();

        foreach (var tableName in tableNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                await _dynamic.DeleteAsync(tableName);
                deleted.Add(tableName);
            }
            catch (Exception)
            {
                failed.Add(tableName);
            }
        }

        return Json(new { deleted, failed });
    }

    private static Dictionary<string, HashSet<string>>? ParseExcludedColumns(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            var raw = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json);
            if (raw is null)
                return null;

            return raw.ToDictionary(
                pair => pair.Key,
                pair => new HashSet<string>(pair.Value, StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);
        }
        catch (System.Text.Json.JsonException)
        {
            // Malformed input from the client just means "no column changes" - never
            // let a bad payload here block the rest of the import.
            return null;
        }
    }



    /// <summary>POST /Import/ClearData</summary>
    public async Task<IActionResult> OnPostClearDataAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        await _import.ClearAllDataAsync();
        await _dynamic.DeleteAllAsync();
        TempData["Success"] = "All imported MIS and custom data was cleared.";
        return RedirectToPage("/Import/Index");
    }

    /// <summary>POST /Import/DeleteCustomTable</summary>
    public async Task<IActionResult> OnPostDeleteCustomTableAsync(string tableName)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        try
        {
            await _dynamic.DeleteAsync(tableName);
            TempData["Success"] = "Custom dataset deleted.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToPage("/Import/Index");
    }

    /// <summary>POST /Import/ImportFromStorage</summary>
    public async Task<IActionResult> OnPostImportFromStorageAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!CanManageData)
            return AdminRequired();

        var folder = _configuration["ImportFiles:StoragePath"];
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            TempData["Error"] = $"Import storage folder was not found: {folder}";
            return RedirectToPage("/Import/Index");
        }

        // "~$name.xlsx" is the lock file Excel leaves while a workbook is open.
        var file = Directory.GetFiles(folder, "*.xlsx")
            .Where(x => !Path.GetFileName(x).StartsWith("~$", StringComparison.Ordinal))
            .OrderByDescending(System.IO.File.GetLastWriteTimeUtc)
            .FirstOrDefault();

        if (file is null)
        {
            TempData["Error"] = "No .xlsx file was found in the configured import folder.";
            return RedirectToPage("/Import/Index");
        }

        try
        {
            await using var stream = System.IO.File.OpenRead(file);
            var result = await _import.ImportAsync(stream, Path.GetFileName(file));
            TempData["Success"] = $"Imported {result.Rows} rows from {Path.GetFileName(file)}.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Import failed: {ex.Message}";
        }

        return RedirectToPage("/Import/Index");
    }

    /// <summary>POST /Import/SyncSharePoint</summary>
    public async Task<IActionResult> OnPostSyncSharePointAsync(string? sharePointLink)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!CanManageData)
            return AdminRequired();

        sharePointLink = sharePointLink?.Trim();
        if (!string.IsNullOrEmpty(sharePointLink))
        {
            // One validator, shared with the service, so the page and the sync
            // cannot disagree about what counts as a usable link.
            var problem = SharePointSyncService.DescribeLinkProblem(sharePointLink);

            if (problem is not null && !Uri.TryCreate(sharePointLink, UriKind.Absolute, out _))
            {
                TempData["Error"] = problem;
                return RedirectToPage("/Import/Index");
            }

            try
            {
                // Saved in SQL: it survives restarts and the auto-sync uses it too.
                await _sharePoint.SaveLinkAsync(sharePointLink, CurrentUser);
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Could not save the link in the SQL database: " + ex.Message;
                return RedirectToPage("/Import/Index");
            }
        }

        // Downloads the file(s) and writes them into the SQL tables straight away.
        var result = await _sharePoint.RunAsync(CurrentUser, force: true);
        if (result.Success) TempData["Success"] = result.Message;
        else TempData["Error"] = result.Message;

        return RedirectToPage("/Import/Index");
    }

    /// <summary>GET /Import/Template - downloads the blank workbook.</summary>
    public IActionResult OnGetTemplate()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        // One template: the same workbook the Templates page offers.
        return RedirectToPage("/Templates/Index", "Sync");
    }

    /// <summary>POST /Import/RemoveSharePointLink</summary>
    public async Task<IActionResult> OnPostRemoveSharePointLinkAsync(string? sharePointLink)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!CanManageData)
            return AdminRequired();

        if (!string.IsNullOrWhiteSpace(sharePointLink))
        {
            await _sharePoint.RemoveLinkAsync(sharePointLink);
            TempData["Success"] = "Saved SharePoint link removed.";
        }

        return RedirectToPage("/Import/Index");
    }

    private async Task<ImportViewModel> BuildModelAsync()
    {
        await _sharePoint.LoadSavedLinksAsync();
        return new ImportViewModel
        {
            CustomTables = await _dynamic.ListAsync(),
            SharePointConfigured = _sharePoint.IsConfigured,
            AutoSyncMinutes = SharePointAutoSyncService.EffectiveMinutes(_configuration),
            NextAutoSyncUtc = _syncState.Snapshot().NextAutoRunUtc,
            LastSyncUtc = _syncState.Snapshot().LastAttemptUtc,
            LastSyncMessage = _syncState.Snapshot().Message,
            LastSyncFailed = _syncState.Snapshot().Failed
        };
    }
}
