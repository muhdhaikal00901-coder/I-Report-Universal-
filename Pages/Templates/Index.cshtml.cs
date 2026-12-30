using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Templates;

/// <summary>
/// URL: /Templates. Download page for Excel templates. Open to every signed-in
/// role (Admin, PIC and User) because "Templates" is not listed in AccessPolicy.
/// </summary>
public sealed class IndexModel : BasePageModel
{
    private const string SyncTemplateFile = "MIS_KPI_Sync_Template.xlsx";
    private const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly IWebHostEnvironment _env;

    public IndexModel(IWebHostEnvironment env)
    {
        _env = env;
    }

    /// <summary>Show the page.</summary>
    public IActionResult OnGet()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        return Page();
    }

    /// <summary>GET /Templates/Sync - downloads the SharePoint sync template.</summary>
    public IActionResult OnGetSync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        var path = Path.Combine(_env.WebRootPath, "templates", SyncTemplateFile);
        if (!System.IO.File.Exists(path))
        {
            TempData["Error"] = "The template file was not found: wwwroot/templates/" + SyncTemplateFile;
            return RedirectToPage("/Templates/Index");
        }

        return PhysicalFile(path, ExcelType, SyncTemplateFile);
    }
}
