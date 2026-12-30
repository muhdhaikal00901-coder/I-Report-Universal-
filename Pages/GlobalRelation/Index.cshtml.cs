using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Models.Relations;

namespace MIS.KPI.Pages.GlobalRelation;

/// <summary>
/// Global relation administration. Relations are intentionally restricted to
/// administrators because they can read from external databases and create
/// shared datasets for the whole MIS application.
///
/// URL: /GlobalRelation. Handlers: AddConnection, Create, Refresh, Delete,
/// DeleteConnection (POST) and TablesJson, ColumnsJson (GET, JSON).
///
/// The form fields are named "Connection.*" and "Relation.*", matching the
/// properties below, so asp-for and model binding line up.
/// </summary>
public sealed class IndexModel : BasePageModel
{
    private readonly GlobalRelationService _relations;

    public IndexModel(GlobalRelationService relations)
    {
        _relations = relations;
    }

    public DatabaseConnectionCreateViewModel Connection { get; set; } = new();
    public RelationCreateViewModel Relation { get; set; } = new();
    public List<DatabaseConnectionEntity> Connections { get; private set; } = new();
    public List<GlobalRelationListItem> Relations { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        Connections = await _relations.ListConnectionsAsync();
        Relations = await _relations.ListRelationsAsync();
        Relation = new RelationCreateViewModel
        {
            Endpoints = new List<RelationEndpointInputModel>
            {
                new() { Alias = "Base" },
                new() { Alias = "Related" }
            }
        };

        return Page();
    }

    /// <summary>POST /GlobalRelation/AddConnection (fields are named "Connection.*").</summary>
    public async Task<IActionResult> OnPostAddConnectionAsync(
        [Bind(Prefix = "Connection")] DatabaseConnectionCreateViewModel model)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Please provide a connection name and valid SQL Server connection string.";
            return RedirectToPage("/GlobalRelation/Index");
        }

        try
        {
            await _relations.AddConnectionAsync(model);
            TempData["Success"] = $"Database connection '{model.Name}' was added and tested successfully.";
        }
        catch (Exception exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToPage("/GlobalRelation/Index");
    }

    /// <summary>POST /GlobalRelation/Create (fields are named "Relation.*").</summary>
    public async Task<IActionResult> OnPostCreateAsync(
        [Bind(Prefix = "Relation")] RelationCreateViewModel model)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        try
        {
            var id = await _relations.CreateRelationAsync(model, CurrentUser);
            TempData["Success"] = $"Global relation '{model.Name}' was created. Its SQL table is ready to use in Data Explorer and Self-Service Analytics.";
        }
        catch (Exception exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToPage("/GlobalRelation/Index");
    }

    // Rebuild a relation from its sources.
    public async Task<IActionResult> OnPostRefreshAsync(int id)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        try
        {
            await _relations.RefreshRelationAsync(id);
            TempData["Success"] = "Global relation refreshed from its source databases.";
        }
        catch (Exception exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToPage("/GlobalRelation/Index");
    }

    // Delete the item and redirect back.
    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        try
        {
            await _relations.DeleteRelationAsync(id);
            TempData["Success"] = "Global relation and its generated SQL table were deleted.";
        }
        catch (Exception exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToPage("/GlobalRelation/Index");
    }

    // Remove a DB connection.
    public async Task<IActionResult> OnPostDeleteConnectionAsync(int id)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        try
        {
            await _relations.RemoveConnectionAsync(id);
            TempData["Success"] = "Database connection removed.";
        }
        catch (Exception exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToPage("/GlobalRelation/Index");
    }

    /// <summary>GET /GlobalRelation/TablesJson?connectionId=</summary>
    public async Task<IActionResult> OnGetTablesJsonAsync(int connectionId)
    {
        if (!RequireAuthentication() || !IsAdmin)
            return Unauthorized();

        try
        {
            return Json(await _relations.ListTablesAsync(connectionId));
        }
        catch (Exception exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    /// <summary>GET /GlobalRelation/ColumnsJson?connectionId=&schemaName=&tableName=</summary>
    public async Task<IActionResult> OnGetColumnsJsonAsync(
        int connectionId,
        string schemaName,
        string tableName)
    {
        if (!RequireAuthentication() || !IsAdmin)
            return Unauthorized();

        try
        {
            return Json(await _relations.ListColumnsAsync(connectionId, schemaName, tableName));
        }
        catch (Exception exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }
}
