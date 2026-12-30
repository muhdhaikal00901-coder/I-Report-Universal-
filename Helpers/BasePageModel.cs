using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MIS.KPI.Helpers;

/// <summary>
/// Base class for every page's back-end (.cshtml.cs). Holds the signed-in
/// user helpers and the access check each page runs first.
///
/// Every role comparison in the application goes through Roles.Is - see the
/// note in Roles.cs for why the previous mix of == and OrdinalIgnoreCase
/// was a real problem rather than a tidiness one.
/// </summary>
public abstract class BasePageModel : PageModel
{
    protected bool IsAuthenticated =>
        !string.IsNullOrWhiteSpace(HttpContext.Session.GetString("UserName"));

    protected bool IsAdmin => Roles.IsAdmin(CurrentRole);

    protected bool IsPic => Roles.IsPic(CurrentRole);

    /// <summary>Import data and enter KPI results. Deleting data stays with administrators.</summary>
    protected bool CanManageData => IsAdmin || IsPic;

    /// <summary>True when the signed-in user holds the given role.</summary>
    protected bool HasRole(string role) => Roles.Is(CurrentRole, role);

    protected string CurrentUser =>
        HttpContext.Session.GetString("UserName") ?? "Unknown";

    /// <summary>
    /// The signed-in role, always one of the values in Roles.All. Anything
    /// unrecognised in the session falls back to User.
    /// </summary>
    protected string CurrentRole =>
        Roles.Normalise(HttpContext.Session.GetString("UserRole"));

    /// <summary>
    /// The page's section = its folder under Pages/ (e.g. "Dashboard" for
    /// Pages/Dashboard/Main.cshtml). This is the key used by AccessPolicy.
    /// </summary>
    protected string Section =>
        (PageContext.ActionDescriptor.ViewEnginePath ?? "")
            .Trim('/')
            .Split('/')[0];

    protected IActionResult LoginRequired()
    {
        TempData["Error"] = "Please log in to continue.";
        return RedirectToPage("/Login/Index");
    }

    protected IActionResult AdminRequired()
    {
        TempData["Error"] = "Administrator access is required for this action.";
        return RedirectToPage("/Dashboard/Main");
    }

    protected bool RequireAuthentication()
    {
        return IsAuthenticated;
    }

    /// <summary>
    /// Call at the top of a handler: returns null when access is allowed,
    /// or the redirect to use when it is not.
    ///
    /// The role is refreshed from SQL first. Without that, the role is only
    /// ever read at sign-in and cached in the session for its full eight-hour
    /// lifetime - so demoting somebody on the Member roles page, or deleting
    /// their account outright, left them holding their old permissions until
    /// they happened to sign out. A revocation that takes up to eight hours
    /// to take effect is not a revocation.
    /// </summary>
    protected IActionResult? CheckAccess()
    {
        if (!IsAuthenticated)
            return LoginRequired();

        var state = RefreshIdentity();

        if (state == IdentityState.Gone)
        {
            HttpContext.Session.Clear();
            TempData["Error"] = "Your account is no longer active. Please sign in again.";
            return RedirectToPage("/Login/Index");
        }

        if (!AccessPolicy.RoleCanAccess(CurrentRole, Section))
        {
            TempData["Error"] = state == IdentityState.Changed
                ? $"Your access level has changed to {CurrentRole}, which does not include that page."
                : $"Your role ({CurrentRole}) does not have access to that page.";

            return RedirectToPage("/Dashboard/Main");
        }

        return null;
    }

    private enum IdentityState
    {
        /// <summary>Account still present, role unchanged since sign-in.</summary>
        Unchanged,

        /// <summary>Account still present, but the stored role has moved.</summary>
        Changed,

        /// <summary>The account no longer exists.</summary>
        Gone
    }

    /// <summary>
    /// Reads the signed-in account back from SQL and updates the session to
    /// match. One indexed lookup by username per request - the same cost as
    /// any other page query, and the only way a role change can take effect
    /// without waiting for a session to expire.
    ///
    /// A database that cannot be reached returns Unchanged rather than
    /// signing everybody out: a transient SQL blip must not eject every user
    /// in the building, and every page that actually needs data will surface
    /// the outage on its own.
    /// </summary>
    private IdentityState RefreshIdentity()
    {
        try
        {
            var db = HttpContext.RequestServices.GetService<AppDbContext>();
            if (db is null) return IdentityState.Unchanged;

            var username = CurrentUser.ToLowerInvariant();

            var stored = db.Users
                .AsNoTracking()
                .Where(x => x.Username.ToLower() == username)
                .Select(x => new { x.Username, x.Role, x.FullName })
                .FirstOrDefault();

            if (stored is null)
                return IdentityState.Gone;

            var fresh = Roles.Normalise(stored.Role);
            var cached = HttpContext.Session.GetString("UserRole") ?? "";

            if (!string.IsNullOrWhiteSpace(stored.FullName))
                HttpContext.Session.SetString("FullName", stored.FullName);

            if (Roles.Is(cached, fresh))
                return IdentityState.Unchanged;

            HttpContext.Session.SetString("UserRole", fresh);
            return IdentityState.Changed;
        }
        catch
        {
            // See the summary: a database blip is not a reason to sign
            // everybody out.
            return IdentityState.Unchanged;
        }
    }

    /// <summary>JSON response for the page's fetch() endpoints.</summary>
    protected JsonResult Json(object? data) => new(data);
}
