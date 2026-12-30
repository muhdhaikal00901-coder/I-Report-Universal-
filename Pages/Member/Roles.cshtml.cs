using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Member;

/// <summary>
/// Appoint roles to members.
///
/// Administrator only. Enforced twice on purpose: AccessPolicy gates the
/// whole Member section on Roles.Admin, and every handler here calls
/// CheckAccess again. A PIC can use the data tooling but cannot appoint
/// anyone - appointing a role grants access to everything in the system, so
/// it stays with the administrator alone, and a page that hands out that
/// access should not depend on a single check staying correct.
/// </summary>
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RolesModel : BasePageModel
{
    private readonly UserStore _users;
    private readonly LogService _logs;
    private readonly ActiveDirectoryService _directory;

    public RolesModel(UserStore users, LogService logs, ActiveDirectoryService directory)
    {
        _users = users;
        _logs = logs;
        _directory = directory;
    }

    public List<DirectoryMember> Members { get; private set; } = new();

    /// <summary>True when the list includes domain members, not only local accounts.</summary>
    public bool FromDirectory => Members.Any(x => x.Source == "Directory");

    /// <summary>
    /// One sentence describing the state of company sign-in, shown on the
    /// page so an administrator can tell "nobody from the domain is listed"
    /// apart from "the domain is switched off" without reading a log file.
    /// </summary>
    public string DirectoryStatus => _directory.StatusText();

    public async Task<IActionResult> OnGetAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        // Passing the directory in is what merges domain members with local
        // accounts. Without it the page lists only people who have already
        // signed in, so a role could not be appointed ahead of a first login.
        Members = await _users.ListDirectoryMembersAsync(_directory);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? username, string? role)
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (string.IsNullOrWhiteSpace(username))
        {
            TempData["Error"] = "No member was selected.";
            return RedirectToPage();
        }

        var target = Roles.Normalise(role);
        var error = await _users.SetRoleAsync(username, target, CurrentUser);

        if (error is not null)
        {
            TempData["Error"] = error;
            return RedirectToPage();
        }

        // Worth logging on its own: a role change alters what someone can
        // reach everywhere in the system, and the Log pages are the only
        // record of who granted it.
        _logs.Add(CurrentUser, "RoleChange", $"Member/Roles: {username} -> {target}");
        TempData["Success"] = $"{username} is now {target}.";

        return RedirectToPage();
    }
}
