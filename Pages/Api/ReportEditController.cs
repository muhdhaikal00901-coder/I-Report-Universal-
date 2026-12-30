using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models;
using System.Text.Json;
using MIS.KPI.Models.Reports;

namespace MIS.KPI.Pages.Api;

/// <summary>
/// Load and save report customisations. Edits are stored per page so every
/// user sees the same report, rather than each browser keeping its own copy.
/// </summary>
// Backs Wwwroot/js/report-editor.js. Edits are saved per page (PageKey) and per element
// (ElementId) in the ReportEdits table, so all users see the same customised report.
// Read = any signed-in user; write/reset = Admin only.
[Route("api/report-edits")]
public sealed class ReportEditController : BaseController
{
    private readonly AppDbContext _db;

    public ReportEditController(AppDbContext db) => _db = db;

    /// <summary>All saved edits for one page, as { elementId: payload }.</summary>
    [HttpGet]

    // GET api/report-edits?page=KEY - returns { elementId: payload } for the page.
    // Rows holding invalid JSON are skipped rather than breaking the whole page.
    public async Task<IActionResult> Get(string page)
    {
        if (!RequireAuthentication())
            return Unauthorized();
        if (string.IsNullOrWhiteSpace(page))
            return BadRequest("page is required");

        var rows = await _db.ReportEdits
            .AsNoTracking()
            .Where(x => x.PageKey == page)
            .ToListAsync();

        var result = new Dictionary<string, JsonElement>();
        foreach (var r in rows)
        {
            try { result[r.ElementId] = JsonDocument.Parse(r.PayloadJson).RootElement.Clone(); }
            catch (JsonException) { /* skip a row that is not valid JSON */ }
        }
        return Json(result);
    }

    // Request body sent by report-editor.js when saving one edit.
    public sealed class SaveRequest
    {
        public string Page { get; set; } = "";
        public string ElementId { get; set; } = "";
        public JsonElement Payload { get; set; }
    }

    /// <summary>Upsert one element's edit. Editing is an admin action.</summary>
    [HttpPost]
    // POST api/report-edits - insert or update (upsert) one element's edit. Admin only.
    public async Task<IActionResult> Save([FromBody] SaveRequest req)
    {
        if (!IsAdmin)
            return StatusCode(StatusCodes.Status403Forbidden);
        if (string.IsNullOrWhiteSpace(req.Page) || string.IsNullOrWhiteSpace(req.ElementId))
            return BadRequest("page and elementId are required");

        var row = await _db.ReportEdits
            .FirstOrDefaultAsync(x => x.PageKey == req.Page && x.ElementId == req.ElementId);

        if (row is null)
        {
            row = new ReportEditEntity { PageKey = req.Page, ElementId = req.ElementId };
            _db.ReportEdits.Add(row);
        }

        row.PayloadJson = req.Payload.ValueKind == JsonValueKind.Undefined
            ? "{}" : req.Payload.GetRawText();
        row.UpdatedUtc = DateTime.UtcNow;
        row.UpdatedBy = HttpContext.Session.GetString("UserName") ?? "";

        await _db.SaveChangesAsync();
        return Ok(new { saved = true });
    }

    /// <summary>Remove one element's edit, or the whole page when elementId is omitted.</summary>
    // POST api/report-edits/reset - delete one element's edit, or every edit on the page
    // when elementId is not supplied. Admin only.
    [HttpPost("reset")]
    public async Task<IActionResult> Reset(string page, string? elementId)
    {
        if (!IsAdmin)
            return StatusCode(StatusCodes.Status403Forbidden);

        var q = _db.ReportEdits.Where(x => x.PageKey == page);
        if (!string.IsNullOrWhiteSpace(elementId))
            q = q.Where(x => x.ElementId == elementId);

        _db.ReportEdits.RemoveRange(await q.ToListAsync());
        await _db.SaveChangesAsync();
        return Ok(new { reset = true });
    }
}
