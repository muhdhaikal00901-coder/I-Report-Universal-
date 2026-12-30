using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages;

/// <summary>Site root "/" (and /Home): send users to the right starting page.</summary>
public sealed class IndexModel : BasePageModel
{
    // Show the page.
    public IActionResult OnGet()
    {
        return IsAuthenticated
            ? RedirectToPage("/Dashboard/Main")
            : RedirectToPage("/Login/Index");
    }
}
