using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Helpers;

/// <summary>
/// Central page-access policy. One place to decide who can open what,
/// instead of scattering role checks through every page.
///
/// Roles: Admin sees everything. PIC (person in charge) can use the
/// analytics and data tooling but not administration. User gets the
/// read-only dashboards. The names come from the Roles class - they used to
/// be bare strings here, which is how PIC ended up gated on rows nothing
/// could ever assign.
///
/// Keys are the Pages/ folder names (the first part of the URL).
/// To change who can see a page, edit this table - nothing else.
/// </summary>
public static class AccessPolicy
{
    private static readonly Dictionary<string, string[]> PagePolicy =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Read-only dashboards - everyone signed in.
            ["Dashboard"] = new[] { Roles.Admin, Roles.Pic, Roles.User },

            // Data workspace - visible to every signed-in role.
            // Query Editor remains hidden in the DataFlow UI.
            ["DataFlow"] = new[] { Roles.Admin, Roles.Pic, Roles.User },

            // Raw table browser can remain temporarily while DataFlow
            // receives its own complete table-data preview.
            ["DataTable"] = new[] { Roles.Admin, Roles.Pic, Roles.User },

            // Custom Data is being retired because DataFlow/Data Explorer
            // already cover its functionality.
            ["CustomData"] = new[] { Roles.Admin, Roles.Pic },

            // Standalone lineage page is being moved into DataFlow.
            ["DataLineage"] = new[] { Roles.Admin, Roles.Pic, Roles.User },

            ["DashboardWidget"] = new[] { Roles.Admin, Roles.Pic },
            // Holds database connections, so administrators only.
            ["GlobalRelation"] = new[] { Roles.Admin },

            // Data administration - Admin and PIC.
            ["KpiData"] = new[] { Roles.Admin, Roles.Pic },
            ["Import"] = new[] { Roles.Admin, Roles.Pic },
            ["Log"] = new[] { Roles.Admin, Roles.Pic },

            // Member administration, including role assignment - Admin
            // only. Listed explicitly rather than left to the
            // unlisted-section default, because that default is permissive
            // and appointing a role grants access to everything else in the
            // system. A PIC manages data; only an Admin appoints people.
            ["Member"] = new[] { Roles.Admin },

            // The manual - everyone signed in. The page hides the
            // administration half by role itself, so there is one document
            // rather than two that drift apart.
            ["Help"] = new[] { Roles.Admin, Roles.Pic, Roles.User },

            // System health exposes connection strings by name and can run a
            // real sync, so it sits with the data administration group rather
            // than with the dashboards.
            ["Admin"] = new[] { Roles.Admin, Roles.Pic },
        };

    /// <summary>
    /// True when the given role may open the given section.
    /// Unlisted sections default to signed-in-only, so adding a new page
    /// never silently exposes administration.
    /// </summary>
    public static bool RoleCanAccess(string? role, string section)
    {
        var normalised = Roles.Normalise(role);

        if (Roles.IsAdmin(normalised))
            return true;

        return !PagePolicy.TryGetValue(section, out var allowed)
            || allowed.Contains(normalised, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>A link the layout shows: a label and the URL it opens.</summary>
public sealed record NavLink(string Label, string Url);

/// <summary>
/// What _Layout.cshtml needs to draw its navigation, worked out here so the
/// layout itself stays markup - the same code-behind split every page uses.
///
/// The sidebar was cut from 19 links to 13. The pages taken out of it open
/// as a pop-up from the page they belong with (RelatedPopups), or from the
/// Help button at the bottom of the sidebar (HelpTabsJson). Each pop-up is
/// still gated by the policy table above, so moving a page out of the menu
/// never widens who can open it.
/// </summary>
public static class LayoutNavigation
{
    /// <summary>
    /// The first folder of the current page's path under Pages/, e.g.
    /// "/Dashboard/ItPerformance" -> "Dashboard". Empty for a top-level page.
    /// </summary>
    public static string SectionOf(string? pagePath)
    {
        var parts = (pagePath ?? "").Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[0] : "";
    }

    /// <summary>The last part of the current page's path, e.g. "ItPerformance".</summary>
    public static string PageOf(string? pagePath)
    {
        var parts = (pagePath ?? "").Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[^1] : "";
    }

    /// <summary>
    /// The pop-up buttons shown beside the breadcrumb on a given section,
    /// filtered to what the role may open.
    /// </summary>
    public static IReadOnlyList<NavLink> RelatedPopups(string? section, string? role, IUrlHelper url)
    {
        var wanted = (section ?? "").ToLowerInvariant() switch
        {
            "import" => new[] { ("Templates", "/Templates/Index", "Templates"), ("Database Relations", "/GlobalRelation/Index", "GlobalRelation") },
            "datatable" => new[] { ("Templates", "/Templates/Index", "Templates") },
            "kpidata" => new[] { ("Templates", "/Templates/Index", "Templates") },
            "dataflow" => new[] { ("Database Relations", "/GlobalRelation/Index", "GlobalRelation") },
            "dashboardwidget" => new[] { ("Chart Builder", "/Dashboard/ChartBuilder", "Dashboard") },
            "log" => new[] { ("System health", "/Admin/Health", "Admin") },
            _ => Array.Empty<(string, string, string)>()
        };

        var links = new List<NavLink>();
        foreach (var (label, page, policyKey) in wanted)
        {
            if (!AccessPolicy.RoleCanAccess(role, policyKey)) continue;
            var href = url.Page(page);
            if (!string.IsNullOrEmpty(href)) links.Add(new NavLink(label, href));
        }
        return links;
    }

    /// <summary>
    /// The Help pop-up's tabs as JSON for site.js (data-page-modal-tabs).
    /// Every signed-in role sees all three.
    /// </summary>
    public static string HelpTabsJson(IUrlHelper url)
    {
        var tabs = new[]
            {
                new { label = "Get started", url = url.Page("/Help/Guide") },
                new { label = "Handbook", url = url.Page("/Help/Index") },
                new { label = "Templates", url = url.Page("/Templates/Index") }
            }
            .Where(t => !string.IsNullOrEmpty(t.url));

        return JsonSerializer.Serialize(tabs);
    }

    /// <summary>Up to two initials for the avatar, e.g. "System Administrator" -> "SA".</summary>
    public static string Initials(string? fullName)
    {
        var initials = string.Concat((fullName ?? "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(2)
            .Select(w => char.ToUpperInvariant(w[0])));
        return initials.Length == 0 ? "?" : initials;
    }
}
