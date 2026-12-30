using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Login;

/// <summary>
/// Sign-in, by either of two routes.
///
///   Company account - checked against the Active Directory domain
///                     controller. Offered only when
///                     ActiveDirectory:Enabled is true, the domain is
///                     configured, and the process is on Windows.
///
///   Local account   - the Users table in SQL Server. Always available, so
///                     there is a way in when the domain is unreachable and
///                     so service accounts do not need domain identities.
///
/// The two are NOT separate worlds. A company sign-in provisions a row in
/// Users on first use (UserStore.EnsureDirectoryAccountAsync), which is what
/// makes role checks, visual ownership, shared-versus-personal dashboards,
/// the Roles page and the activity log behave identically for both.
/// </summary>
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LoginModel : BasePageModel
{
    private readonly UserStore _users;
    private readonly LogService _logs;
    private readonly ActiveDirectoryService _directory;

    public LoginModel(UserStore users, LogService logs, ActiveDirectoryService directory)
    {
        _users = users;
        _logs = logs;
        _directory = directory;
    }

    /// <summary>Whether to show the company option at all. Read by the view.</summary>
    public bool DirectoryAvailable => _directory.IsEnabled;

    /// <summary>Label for the company option, from appsettings.</summary>
    public string DirectoryName => _directory.DisplayName;

    // Show the page.
    public IActionResult OnGet()
    {
        if (IsAuthenticated)
            return RedirectToPage("/Dashboard/Main");

        return Page();
    }

    // Handle the form post.
    public async Task<IActionResult> OnPostAsync(
        string? username,
        string? password,
        string? role,
        string? method)
    {
        username = username?.Trim();
        password ??= string.Empty;
        role = string.IsNullOrWhiteSpace(role) ? Roles.User : role.Trim();

        // Default to the company route when it is on, so the common case is
        // one click; fall back to local whenever it is not available, which
        // also covers an old bookmark posting without the field.
        method = (method ?? "").Trim().ToLowerInvariant();
        var useDirectory = _directory.IsEnabled && method != "local";

        ViewData["LastUsername"] = username;
        ViewData["LastRole"] = role;
        ViewData["LastMethod"] = useDirectory ? "directory" : "local";

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            TempData["Error"] = "Please enter your username and password.";
            return Page();
        }

        return useDirectory
            ? await SignInWithDirectoryAsync(username, password, role)
            : await SignInWithLocalAccountAsync(username, password, role);
    }

    // -----------------------------------------------------------------
    // Company account
    // -----------------------------------------------------------------
    private async Task<IActionResult> SignInWithDirectoryAsync(
        string username,
        string password,
        string requestedRole)
    {
        var result = _directory.Authenticate(username, password);

        if (!result.Success)
        {
            // Logged so a run of failures against a healthy domain is visible
            // in Admin > Logs, but the message the user sees never says which
            // half was wrong.
            _logs.Add(username, "LoginFailed", "Login/Index (company): " + result.Error);
            TempData["Error"] = result.Error;
            return Page();
        }

        // Group membership can PROMOTE on first sign-in; it never demotes an
        // appointment made on the Roles page. A member in no mapped group
        // keeps whatever they already have, and a brand-new member starts as
        // a read-only User.
        var fromGroups = _directory.RoleFromGroups(result.Groups);

        var account = await _users.EnsureDirectoryAccountAsync(
            result.Username,
            result.DisplayName,
            fromGroups ?? Roles.User);

        if (fromGroups is not null && Roles.Rank(fromGroups) > Roles.Rank(account.Role))
            await _users.SetRoleAsync(account.Username, fromGroups, "directory");

        var effective = (await _users.FindAsync(account.Username))?.Role ?? Roles.User;

        if (!GuardRequestedRole(requestedRole, effective))
            return Page();

        StartSession(account.Username, effective, account.FullName);

        _logs.Add(account.Username, "Login", "Login/Index (company account)");
        TempData["Success"] = $"Welcome back, {account.FullName}!";

        return RedirectToPage("/Dashboard/Main");
    }

    // -----------------------------------------------------------------
    // Local account
    // -----------------------------------------------------------------
    private async Task<IActionResult> SignInWithLocalAccountAsync(
        string username,
        string password,
        string requestedRole)
    {
        var user = await _users.FindAsync(username);

        if (user is null || !await _users.ValidateAsync(username, password))
        {
            // A company account has no local password, so it lands here if
            // somebody picks the wrong option. Say which option to use rather
            // than letting them retype a correct password three times.
            if (user is not null && UserSource.Of(user) == UserSource.Directory)
            {
                TempData["Error"] =
                    $"That is a {_directory.DisplayName.ToLowerInvariant()}. Choose it above and sign in with your company password.";
                return Page();
            }

            TempData["Error"] = "Invalid username or password.";
            return Page();
        }

        if (!GuardRequestedRole(requestedRole, user.Role))
            return Page();

        StartSession(user.Username, user.Role, user.FullName);

        _logs.Add(user.Username, "Login", "Login/Index (local account)");
        TempData["Success"] = $"Welcome back, {user.FullName}!";

        return RedirectToPage("/Dashboard/Main");
    }

    // -----------------------------------------------------------------
    // Shared
    // -----------------------------------------------------------------

    /// <summary>
    /// The role chosen on the form can only RESTRICT access for this session;
    /// it never grants anything the account does not already hold.
    /// </summary>
    private bool GuardRequestedRole(string requested, string actual)
    {
        if (Roles.Rank(requested) <= Roles.Rank(actual))
            return true;

        TempData["Error"] = $"This account does not have {requested} privileges.";
        return false;
    }

    private void StartSession(string username, string role, string fullName)
    {
        // Cleared first: a fresh session id on every sign-in is what stops a
        // previous user's session values leaking into this one.
        HttpContext.Session.Clear();
        HttpContext.Session.SetString("LoginSessionId", Guid.NewGuid().ToString("N"));
        HttpContext.Session.SetString("UserName", username);
        HttpContext.Session.SetString("UserRole", role);
        HttpContext.Session.SetString("FullName", fullName);
    }
}
