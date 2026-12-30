using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Login;

public sealed class LogoutModel : BasePageModel
{
    private readonly LogService _logs;

    public LogoutModel(LogService logs)
    {
        _logs = logs;
    }

    // Show the page.
    public IActionResult OnGet()
    {
        if (IsAuthenticated)
            _logs.Add(CurrentUser, "Logout", "Login/Logout");

        HttpContext.Session.Clear();
        TempData["Success"] = "You have been logged out.";

        return RedirectToPage("/Login/Index");
    }

    // The old MVC action accepted any verb, so a POST still logs out.
    public IActionResult OnPost() => OnGet();
}
