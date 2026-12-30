namespace MIS.KPI.Helpers;

/// <summary>
/// The system's roles, in one place.
///
/// Before this existed the string "Admin" appeared as a bare literal in seven
/// places - _Layout.cshtml (twice), BasePageModel, Login.cshtml,
/// Login.cshtml.cs and AccessPolicy - and they did not all agree. One of them
/// (_Layout line 182) compared with == rather than OrdinalIgnoreCase, so an
/// account whose role was stored as "admin" passed every check in the system
/// EXCEPT that one, and the admin nav item silently disappeared for them.
///
/// The other fault this fixes is that PIC was unreachable. AccessPolicy gated
/// 11 of its 12 sections on { Admin, PIC }, but nothing could ever set a role
/// to PIC: the login dropdown offered only Admin and User, and
/// UserStore.RegisterAsync hardcoded "User". Every rule mentioning PIC was
/// dead, and a row that read as "two roles allowed" was Admin-only in
/// practice. Roles are now assigned on the Admin > Roles page, which makes
/// PIC reachable for the first time.
/// </summary>
public static class Roles
{
    /// <summary>Full access, including administration and role assignment.</summary>
    public const string Admin = "Admin";

    /// <summary>Person in charge - analytics and data tooling, no administration.</summary>
    public const string Pic = "PIC";

    /// <summary>Read-only dashboards. The default for anyone not appointed.</summary>
    public const string User = "User";

    /// <summary>Every role, in descending order of access.</summary>
    public static readonly string[] All = { Admin, Pic, User };

    /// <summary>What each role means, for the assignment page.</summary>
    public static string Describe(string? role) => Normalise(role) switch
    {
        Admin => "Full access, including imports, logs and role assignment.",
        Pic => "Analytics and data tooling. No administration.",
        _ => "Read-only dashboards."
    };

    /// <summary>
    /// The single comparison used everywhere. Case-insensitive, whitespace
    /// tolerant, and never throws on null.
    /// </summary>
    public static bool Is(string? role, string target) =>
        string.Equals(Normalise(role), target, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// How much access a role carries, as a number: Admin 3, PIC 2, User 1.
    ///
    /// Needed because "is this role at least that role" was being written as
    /// a string comparison at every call site, which cannot express it - the
    /// sign-in page compared only against "Admin", so a PIC account could
    /// select PIC and an Admin could not sign in AS a PIC to check what that
    /// role sees. Ranking makes the question answerable in one place.
    /// </summary>
    public static int Rank(string? role) => Normalise(role) switch
    {
        Admin => 3,
        Pic => 2,
        _ => 1
    };

    public static bool IsAdmin(string? role) => Is(role, Admin);

    public static bool IsPic(string? role) => Is(role, Pic);

    /// <summary>
    /// Maps anything unrecognised - null, blank, a typo, a role removed in a
    /// later version - down to User. Failing closed matters here: the
    /// alternative is an unknown string reaching AccessPolicy, which would
    /// fall through its "unlisted section" branch and grant more than
    /// intended.
    /// </summary>
    public static string Normalise(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return User;

        var trimmed = role.Trim();
        foreach (var known in All)
        {
            if (string.Equals(trimmed, known, StringComparison.OrdinalIgnoreCase))
                return known;   // canonical casing, so storage is consistent
        }

        return User;
    }
}
