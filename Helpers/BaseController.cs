using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Helpers;

/// <summary>
/// Base for the JSON API controllers in Controllers/Api (the pages
/// themselves use Helpers/BasePageModel.cs).
/// </summary>
// Session-based login helpers. The session keys are "UserName" and "UserRole",
// written by Pages/Login/Index.cshtml.cs. Duplicated in Helpers/BasePageModel.cs
// for Razor Pages - keep the two in sync.
public abstract class BaseController : Controller
{
    // True when someone is logged in (a UserName exists in the session).
    protected bool IsAuthenticated =>
        !string.IsNullOrWhiteSpace(HttpContext.Session.GetString("UserName"));

    // True only for the "Admin" role.
    protected bool IsAdmin =>
        string.Equals(
            HttpContext.Session.GetString("UserRole"),
            "Admin",
            StringComparison.OrdinalIgnoreCase);

    // Logged-in username, or "Unknown" if not logged in.
    protected string CurrentUser =>
        HttpContext.Session.GetString("UserName") ?? "Unknown";

    protected string CurrentRole =>
        HttpContext.Session.GetString("UserRole") ?? "User";

    // Sends the user to the login page with an error message.
    protected IActionResult LoginRequired()
    {
        TempData["Error"] = "Please log in to continue.";
        return RedirectToPage("/Login/Index");
    }

    // Sends non-admins back to the main dashboard with an error message.
    protected IActionResult AdminRequired()
    {
        TempData["Error"] = "Administrator access is required for this action.";
        return RedirectToPage("/Dashboard/Main");
    }

    // Simple yes/no login check (same as IsAuthenticated).
    protected bool RequireAuthentication()
    {
        return IsAuthenticated;
    }

    /// <summary>Kept for existing callers; the rules live in AccessPolicy.</summary>
    public static bool RoleCanAccess(string? role, string controller) =>
        AccessPolicy.RoleCanAccess(role, controller);

    // Call at the top of an action. Returns null = allowed, otherwise a redirect to return.
    // Checks: logged in -> role allowed for this controller (AccessPolicy).
    protected IActionResult? CheckAccess()
    {
        if (!IsAuthenticated)
            return LoginRequired();

        var controller = ControllerContext.ActionDescriptor.ControllerName;
        if (!AccessPolicy.RoleCanAccess(CurrentRole, controller))
        {
            TempData["Error"] = $"Your role ({CurrentRole}) does not have access to that page.";
            return RedirectToPage("/Dashboard/Main");
        }
        return null;
    }
}
