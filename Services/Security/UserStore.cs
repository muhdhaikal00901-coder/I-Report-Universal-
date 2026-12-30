using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.Users;

// ---------------------------------------------------------------------------
// Active Directory
// ---------------------------------------------------------------------------
// ACTIVE. ActiveDirectoryService at the bottom of this file authenticates
// against the domain controller and reads a member's details and group
// membership; ListDirectoryMembersAsync merges domain members with local
// accounts so the Roles page lists both.
//
// The packages build on every platform but only work on Windows, so every
// entry point here is guarded by OperatingSystem.IsWindows().
// ---------------------------------------------------------------------------
#pragma warning disable CA1416 // Windows-only APIs; guarded by IsWindows()

namespace MIS.KPI.Services.Security;

/// <summary>
/// User accounts, persisted in the Users table in SQL Server.
///
/// Local passwords are stored as salted PBKDF2 hashes. The first administrator
/// is created by Program.cs from configuration; see SeedAdmin in the README.
/// </summary>
public sealed class UserStore
{
    private readonly AppDbContext _db;

    public UserStore(AppDbContext db)
    {
        _db = db;
    }

    public Task<User?> FindAsync(string username)
    {
        var normalized = username.Trim().ToLowerInvariant();
        return _db.Users.FirstOrDefaultAsync(x => x.Username.ToLower() == normalized);
    }

    public async Task<bool> ExistsAsync(string username) =>
        await FindAsync(username) is not null;

    public async Task<bool> ValidateAsync(string username, string password)
    {
        var user = await FindAsync(username);
        if (user is null) return false;

        // A directory account carries no local password, so it can never be
        // used on the local sign-in route.
        if (string.IsNullOrEmpty(user.PasswordHash)) return false;

        return VerifyPassword(password, user.PasswordHash);
    }

    public async Task<bool> RegisterAsync(string username, string password, string fullName)
    {
        if (await ExistsAsync(username))
            return false;

        _db.Users.Add(new User
        {
            Username = username.Trim(),
            PasswordHash = HashPassword(password),
            FullName = fullName.Trim(),
            // Anyone who has not been appointed a role stays a User. Role is
            // granted on the Admin > Roles page, never claimed at signup.
            Role = Roles.User,
            CreatedAtUtc = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        return true;
    }

    // -----------------------------------------------------------------
    // Role assignment
    // -----------------------------------------------------------------

    /// <summary>Every account, admins first, then by name.</summary>
    public async Task<List<User>> ListAsync()
    {
        var users = await _db.Users.AsNoTracking().ToListAsync();

        return users
            .OrderBy(x => Array.IndexOf(Roles.All, Roles.Normalise(x.Role)))
            .ThenBy(x => x.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<int> CountAdminsAsync()
    {
        var users = await _db.Users.AsNoTracking().Select(x => x.Role).ToListAsync();
        return users.Count(Roles.IsAdmin);
    }

    /// <summary>
    /// Appoints a role. Returns null on success, or the reason it was
    /// refused.
    ///
    /// The last-administrator guard is the important part: without it, an
    /// admin can demote themselves, and with no admin left nobody can reach
    /// this page to put one back. Recovery would mean editing the Users
    /// table by hand in SQL Server.
    /// </summary>
    public async Task<string?> SetRoleAsync(string username, string? role, string actingUser)
    {
        var user = await _db.Users.FirstOrDefaultAsync(
            x => x.Username.ToLower() == username.Trim().ToLowerInvariant());

        if (user is null)
            return "That account no longer exists.";

        var target = Roles.Normalise(role);
        var current = Roles.Normalise(user.Role);

        if (target == current)
            return null;   // nothing to do, not an error

        if (Roles.IsAdmin(current) && !Roles.IsAdmin(target))
        {
            if (await CountAdminsAsync() <= 1)
                return "This is the only administrator. Appoint another before changing this one.";
        }

        user.Role = target;
        await _db.SaveChangesAsync();
        return null;
    }

    // -----------------------------------------------------------------
    // Directory members
    // -----------------------------------------------------------------

    /// <summary>
    /// Everyone who can be appointed a role.
    ///
    /// Today that is the local Users table. Under AD it becomes the domain's
    /// members - which is why the Roles page reads from this method rather
    /// than from ListAsync directly. Swapping the source then changes this
    /// one method and nothing else: the appointment itself still writes a
    /// role onto a row here, so an appointed role survives whether the
    /// person signs in locally or through the domain.
    /// </summary>
    public async Task<List<DirectoryMember>> ListDirectoryMembersAsync(
        ActiveDirectoryService? directory = null)
    {
        var users = await ListAsync();

        var local = users.Select(x => new DirectoryMember
        {
            Username = x.Username,
            DisplayName = x.FullName,
            Role = Roles.Normalise(x.Role),
            Source = UserSource.Of(x) == UserSource.Directory ? "Directory" : "Local account"
        }).ToList();

        // Domain sign-in off, or not running on Windows: local accounts are
        // the whole picture, exactly as before.
        if (directory is null || !directory.IsEnabled)
            return local;

        // A member who has signed in at least once already has a row above;
        // the directory listing fills in everyone who has not, so an
        // administrator can appoint a role BEFORE that person's first login
        // rather than having to wait for them to appear.
        var assigned = local.ToDictionary(x => x.Username.ToLowerInvariant(), x => x);
        var merged = new List<DirectoryMember>(local);

        foreach (var member in directory.ListMembers())
        {
            if (assigned.ContainsKey(member.Username.ToLowerInvariant()))
                continue;

            // Not appointed = User. This is the rule that makes the whole
            // domain safe to list: every unlisted member shows as a read-only
            // User until somebody appoints them. A job title is NOT a
            // permission.
            member.Role = Roles.User;
            merged.Add(member);
        }

        return merged
            .OrderBy(x => Array.IndexOf(Roles.All, x.Role))
            .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Makes a domain member a first-class account in this system.
    ///
    /// This is what stops directory sign-in being a parallel world. Every
    /// other feature - role checks, visual ownership, the activity log, the
    /// Roles page, "shared vs personal" dashboards - is keyed on a row in
    /// Users. A domain member therefore gets a row on first sign-in, with no
    /// usable password hash, and from that moment behaves identically to a
    /// local account everywhere in the application.
    ///
    /// An existing row is updated, never overwritten: the display name and
    /// department refresh from the directory, but the ROLE is left alone,
    /// because a role here is an appointment made on the Roles page and must
    /// outlive any directory change.
    /// </summary>
    public async Task<User> EnsureDirectoryAccountAsync(
        string username,
        string displayName,
        string? suggestedRole = null)
    {
        var existing = await FindAsync(username);

        if (existing is not null)
        {
            if (!string.IsNullOrWhiteSpace(displayName) && existing.FullName != displayName)
            {
                existing.FullName = displayName;
                await _db.SaveChangesAsync();
            }

            return existing;
        }

        var user = new User
        {
            Username = username.Trim(),
            FullName = string.IsNullOrWhiteSpace(displayName) ? username.Trim() : displayName,
            // No local password. ValidateAsync rejects an empty hash, so this
            // row cannot be used to sign in through the local path.
            PasswordHash = "",
            Role = Roles.Normalise(suggestedRole),
            CreatedAtUtc = DateTime.UtcNow
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        return user;
    }

    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 600_000;

    /// <summary>
    /// PBKDF2-HMAC-SHA256 with a random salt per password, stored as
    /// "iterations.salt.hash" so the cost can be raised later without
    /// invalidating existing accounts.
    /// </summary>
    public static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);

        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(key)}";
    }

    public static bool VerifyPassword(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var iterations) || iterations <= 0)
            return false;

        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            if (expected.Length != KeySize) return false;

            var actual = Rfc2898DeriveBytes.Pbkdf2(
                password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>
/// Where an account came from. Stored on the user row so the Roles page can
/// say so, and so a directory account is never offered a password reset it
/// cannot action.
/// </summary>
public static class UserSource
{
    public const string Local = "Local";
    public const string Directory = "Directory";

    /// <summary>
    /// A directory account is simply one with no local password hash. Derived
    /// rather than stored: an extra column would mean another migration, and
    /// this is already true by construction - EnsureDirectoryAccountAsync is
    /// the only thing that writes an empty hash, and ValidateAsync rejects an
    /// empty hash, so such a row can never sign in locally.
    /// </summary>
    public static string Of(User user) =>
        string.IsNullOrEmpty(user.PasswordHash) ? Directory : Local;
}

/// <summary>
/// Active Directory sign-in and member lookup.
///
/// Two things it deliberately does NOT do:
///
///   * It never stores the password. ValidateCredentials is the whole
///     exchange; nothing is written to the Users table but a display name.
///   * It never decides a role from a job title. Roles come from GROUP
///     membership mapped in appsettings, or from an explicit appointment on
///     the Roles page. "Manager" in the directory is a job, not a permission.
///
/// Everything is guarded twice - by the Enabled switch and by
/// OperatingSystem.IsWindows() - so the same build runs on a developer's
/// Linux container and on the Windows server without a code change.
/// </summary>
public sealed class ActiveDirectoryService
{
    private readonly IConfiguration _config;
    private readonly ILogger<ActiveDirectoryService> _log;

    public ActiveDirectoryService(IConfiguration config, ILogger<ActiveDirectoryService> log)
    {
        _config = config;
        _log = log;
    }

    public string Domain => (_config["ActiveDirectory:Domain"] ?? "").Trim();
    public string Server => (_config["ActiveDirectory:Server"] ?? "").Trim();

    /// <summary>
    /// Whether the domain option is offered on the sign-in page at all. Off
    /// when switched off in configuration, when the domain is not filled in,
    /// or when the process is not on Windows - the directory APIs do not
    /// exist elsewhere, and offering an option that always fails is worse
    /// than not offering it.
    /// </summary>
    public bool IsEnabled =>
        _config.GetValue("ActiveDirectory:Enabled", false)
        && !string.IsNullOrWhiteSpace(Domain)
        && OperatingSystem.IsWindows();

    /// <summary>Label shown beside the option on the sign-in page.</summary>
    public string DisplayName =>
        string.IsNullOrWhiteSpace(_config["ActiveDirectory:DisplayName"])
            ? "Company account"
            : _config["ActiveDirectory:DisplayName"]!;

    /// <summary>
    /// Checks a username and password against the domain controller and
    /// brings back what the directory knows about that person.
    /// </summary>
    public AdResult Authenticate(string username, string password)
    {
        if (!IsEnabled)
            return AdResult.Fail("Company sign-in is not configured on this server.");

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return AdResult.Fail("Please enter your username and password.");

        try
        {
            // An unreachable or misconfigured controller THROWS rather than
            // returning false. Without this handler a domain outage would
            // reach the user as a 500 page instead of a sign-in failure.
            using var context = string.IsNullOrWhiteSpace(Server)
                ? new PrincipalContext(ContextType.Domain, Domain, username, password)
                : new PrincipalContext(ContextType.Domain, Server, Domain, username, password);

            if (!context.ValidateCredentials(username, password))
                return AdResult.Fail("Invalid username or password.");

            var result = new AdResult { Success = true, Username = username.Trim() };

            using var principal = UserPrincipal.FindByIdentity(context, username);
            if (principal is not null)
            {
                result.DisplayName = principal.DisplayName ?? principal.Name ?? username;
                result.Email = principal.EmailAddress ?? "";

                try
                {
                    var entry = (DirectoryEntry)principal.GetUnderlyingObject();
                    result.Title = entry.Properties["title"]?.Value?.ToString() ?? "";
                    result.Department = entry.Properties["department"]?.Value?.ToString() ?? "";
                    result.EmployeeId = entry.Properties["employeeID"]?.Value?.ToString() ?? "";
                }
                catch (Exception ex)
                {
                    // Signed in fine; just could not read the extra attributes.
                    _log.LogDebug(ex, "Directory attributes unavailable for {User}.", username);
                }

                try
                {
                    foreach (var group in principal.GetGroups())
                    {
                        if (!string.IsNullOrWhiteSpace(group.Name))
                            result.Groups.Add(group.Name);
                    }
                }
                catch (Exception ex)
                {
                    // Group enumeration can be refused on a locked-down
                    // domain. The sign-in still stands; the person simply
                    // gets the default role until somebody appoints them.
                    _log.LogDebug(ex, "Group membership unavailable for {User}.", username);
                }
            }
            else
            {
                result.DisplayName = username.Trim();
            }

            return result;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Directory sign-in failed for {User}.", username);
            return AdResult.Fail("Could not reach the company directory. Please try again, or use a local account.");
        }
    }

    /// <summary>
    /// Turns group membership into a role, using the lists in appsettings.
    /// Returns null when nothing matches, which means "leave whatever the
    /// Roles page already appointed" rather than "demote to User".
    /// </summary>
    public string? RoleFromGroups(IEnumerable<string> groups)
    {
        var names = groups
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .ToList();

        if (names.Count == 0) return null;

        if (MatchesAny(names, "ActiveDirectory:AdminGroups")) return Roles.Admin;
        if (MatchesAny(names, "ActiveDirectory:PicGroups")) return Roles.Pic;
        if (MatchesAny(names, "ActiveDirectory:UserGroups")) return Roles.User;

        return null;
    }

    private bool MatchesAny(List<string> groups, string key)
    {
        var configured = _config.GetSection(key).Get<string[]>() ?? [];

        return configured
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Any(wanted => groups.Any(actual =>
                actual.Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Every person in the directory, so roles can be appointed before a
    /// first sign-in. Returns an empty list rather than throwing when the
    /// directory is unavailable - the Roles page still has to render.
    /// </summary>
    public List<DirectoryMember> ListMembers()
    {
        var members = new List<DirectoryMember>();
        if (!IsEnabled) return members;

        try
        {
            using var context = new PrincipalContext(ContextType.Domain);
            using var searcher = new PrincipalSearcher(new UserPrincipal(context));

            foreach (var result in searcher.FindAll())
            {
                if (result is not UserPrincipal principal) continue;

                var account = principal.SamAccountName ?? "";
                if (string.IsNullOrWhiteSpace(account)) continue;

                var member = new DirectoryMember
                {
                    Username = account,
                    DisplayName = principal.DisplayName ?? account,
                    Email = principal.EmailAddress ?? "",
                    Role = Roles.User,
                    Source = "Directory"
                };

                try
                {
                    var entry = (DirectoryEntry)principal.GetUnderlyingObject();
                    member.Title = entry.Properties["title"]?.Value?.ToString() ?? "";
                    member.Department = entry.Properties["department"]?.Value?.ToString() ?? "";
                    member.EmployeeId = entry.Properties["employeeID"]?.Value?.ToString() ?? "";
                }
                catch
                {
                    // One unreadable account must not empty the whole list.
                }

                members.Add(member);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not list directory members.");
            return [];
        }

        return members;
    }

    /// <summary>
    /// What an administrator sees on the sign-in and Roles pages when the
    /// directory is misconfigured - a sentence, not a stack trace.
    /// </summary>
    public string StatusText()
    {
        if (!_config.GetValue("ActiveDirectory:Enabled", false))
            return "Company sign-in is switched off (ActiveDirectory:Enabled is false).";
        if (string.IsNullOrWhiteSpace(Domain))
            return "Company sign-in is on but ActiveDirectory:Domain is empty.";
        if (!OperatingSystem.IsWindows())
            return "Company sign-in needs Windows; this server is not running Windows.";
        return $"Company sign-in is active against {Domain}" +
               (string.IsNullOrWhiteSpace(Server) ? "." : $" via {Server}.");
    }
}

/// <summary>The outcome of one directory sign-in attempt.</summary>
public sealed class AdResult
{
    public bool Success { get; set; }
    public string Error { get; set; } = "";
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Title { get; set; } = "";
    public string Department { get; set; } = "";
    public string EmployeeId { get; set; } = "";
    public List<string> Groups { get; } = [];

    public static AdResult Fail(string message) => new() { Success = false, Error = message };
}

/// <summary>
/// Somebody who can hold a role - a local account, a domain member, or a
/// domain member who has already signed in and therefore has both. The extra
/// fields are populated only for directory members.
/// </summary>
public sealed class DirectoryMember
{
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = Roles.User;
    public string Source { get; set; } = "";

    // Directory-only. Blank for local accounts.
    public string Email { get; set; } = "";
    public string Title { get; set; } = "";
    public string Department { get; set; } = "";
    public string EmployeeId { get; set; } = "";
}
#pragma warning restore CA1416
