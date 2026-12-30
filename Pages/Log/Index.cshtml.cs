using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Data;
using MIS.KPI.Models.Logging;
using MIS.KPI.Models.Dashboard;

namespace MIS.KPI.Pages.Log;

public sealed class IndexModel : BasePageModel
{
    private readonly AppDbContext _db;

    public IndexModel(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>Which tab is showing: "sessions" (default) or "users".</summary>
    public string View { get; private set; } = "sessions";

    /// <summary>One row per login session (Sessions tab).</summary>
    public List<LogSessionSummary> Sessions { get; private set; } = new();

    /// <summary>One row per user (By User tab).</summary>
    public List<UserLogSummary> Users { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync(string? view = null, int pageNumber = 1, int pageSize = 15)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        View = string.Equals(view, "users", StringComparison.OrdinalIgnoreCase) ? "users" : "sessions";
        pageSize = LogSessions.NormalizePageSize(pageSize);
        var page = Math.Max(1, pageNumber);

        int totalItems;
        if (View == "users")
        {
            (Users, totalItems, page) = await LogSessions.GetUserPageAsync(_db, page, pageSize);
        }
        else
        {
            (Sessions, totalItems, page) = await LogSessions.GetSessionPageAsync(_db, page, pageSize);
        }

        ViewData["Pagination"] = new PaginationViewModel
        {
            CurrentPage = page,
            PageSize = pageSize,
            TotalItems = totalItems,
            Page = "/Log/Index",
            RouteValues = new Dictionary<string, string?>
            {
                ["view"] = View,
                ["pageSize"] = pageSize.ToString()
            }
        };

        return Page();
    }
}
