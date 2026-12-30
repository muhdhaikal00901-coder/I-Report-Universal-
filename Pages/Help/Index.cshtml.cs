using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Help;

/// <summary>
/// The handbook: the reference half of the documentation.
///
/// Rebuilt to stop overlapping the tutorial. The tutorial teaches you to do a
/// thing; this explains what the thing IS, every rule it follows, and why it
/// was built that way. They used to say the same material twice, which meant
/// a correction had to be made in two places and usually was not.
///
/// So the writing here answers a different question. Not "press Share, then
/// Copy link" - that is lesson six - but "a percentage column is averaged
/// rather than summed, and here is the rule that decides which".
///
/// Entries carry their own keywords because somebody looking for "RM" or
/// "blank" will not search for the heading those live under.
/// </summary>
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HelpModel : BasePageModel
{
    public bool ShowAdmin => IsAdmin || IsPic;
    public bool ShowAdminOnly => IsAdmin;
    public string Role => CurrentRole;

    public List<Entry> Entries { get; private set; } = new();

    public List<string> Sections =>
        Entries.Where(x => !string.IsNullOrWhiteSpace(x.Section))
               .Select(x => x.Section)
               .Distinct()
               .ToList();

    public IActionResult OnGet()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        Entries = All()
            .Where(x => (!x.Admin || ShowAdmin) && (!x.AdminOnly || ShowAdminOnly))
            .ToList();

        return Page();
    }

    private static List<Entry> All() =>
    [
        // ============================ ACCESS ==============================
        new()

        {
            Section = "Access",
            Title = "The two ways in",
            Image = "01-signin.svg",
            Keywords = "login sign in password active directory AD domain windows local account",
            Summary = "Company sign-in checks the Active Directory domain controller. Local "
                    + "sign-in checks the Users table in SQL. Both are always available when "
                    + "both are configured.",
            Rules =
            [
                "The company option appears only when `ActiveDirectory:Enabled` is true, a domain is configured, **and** the process is running on Windows. An option that always fails is worse than no option.",
                "A company account has no local password hash, so it can never be used on the local route — and the sign-in page says which route an account belongs to rather than refusing it silently.",
                "The **Sign in as** dropdown restricts a session to a level at or below the account's own. It never grants.",
                "First company sign-in creates a row in the member list with no password. From then on the account is indistinguishable from a local one for roles, ownership and logging."
            ],
            Why = "Keeping both routes live is deliberate. A domain outage would otherwise lock "
                + "everybody out of a system whose data has nothing to do with the domain, and "
                + "service accounts would need domain identities they have no other use for."
        },

        new()
        {
            Section = "Access",
            Title = "Roles and what each can do",
            Image = "12-roles.svg",
            Keywords = "role admin pic user permission access rights appoint promote demote",
            Summary = "Three roles. Admin does everything; PIC has the data tooling without "
                    + "administration; User reads dashboards.",
            Rules =
            [
                "**Admin** — imports, logs, role assignment, and saving layouts for everyone.",
                "**PIC** — Data Explorer, DataFlow Studio, the Widget Builder, imports. No role assignment.",
                "**User** — read-only dashboards. The default for anyone not appointed.",
                "A role is re-read from SQL on **every request**. A change applies on the person's next page load; a deleted account is signed out on its next click.",
                "Directory group membership can promote on sign-in, but never demotes an appointment made on the Member roles page.",
                "Job titles grant nothing. Being called a manager in the directory is not a permission."
            ],
            Why = "The role used to be cached in the session for its full eight-hour life, so "
                + "revoking access took until the next morning. A revocation that slow is not a "
                + "revocation."
        },

        // ========================== DASHBOARDS ============================
        new()
        {
            Section = "Dashboards",
            Title = "What a card's colour is claiming",
            Image = "03-card-states.svg",
            Keywords = "card colour color green amber red slate status target reference no data live",
            Summary = "Four states, each printed as a word as well as a colour.",
            Rules =
            [
                "**Green · On target** — at or above target.",
                "**Amber · In progress** — under way, pending, or inside the watch band.",
                "**Red · Needs attention** — behind, delayed or breached.",
                "**Slate · Reference** — no target exists to judge it against. Neither a pass nor a failure.",
                "A **LIVE** badge means the figure was computed from imported data on this request rather than read from a stored score."
            ],
            Why = "Colour is never the only signal, because it does not survive a greyscale "
                + "printout, a projector with bad colour, or a colour-blind reader. Reference "
                + "exists as its own state because painting an untargeted count red would raise "
                + "an alarm about nothing."
        },

        new()
        {
            Section = "Dashboards",
            Title = "How a figure is calculated",
            Image = "05-explain.svg",
            Keywords = "aggregation sum average count min max blank null zero non-numeric skip",
            Summary = "Every visual aggregates the same way, through one shared routine, so a "
                    + "card and the chart beside it cannot disagree.",
            Rules =
            [
                "**Sum, Average, Min, Max** read the parseable numbers and ignore everything else. An average of 10, \"n/a\", 20 is **15**, not 10.",
                "**Count** counts non-blank cells rather than numbers, so counting a text column works.",
                "A group with nothing to measure yields **null**, drawn as a gap — not a zero. A zero bar would claim the measure really was nil.",
                "Numbers are parsed with commas, percent signs, non-breaking spaces and a currency prefix (`RM`, `MYR`, `$`) stripped. The browser and the server use identical rules.",
                "A greater-than or less-than filter needs both sides to parse as numbers; rows that do not are excluded."
            ],
            Why = "The browser stripped `RM` and the server did not, so a cell reading \"RM 1,234\" "
                + "sorted and shaded correctly in a table while contributing nothing at all to the "
                + "card built on the same column."
        },

        new()
        {
            Section = "Dashboards",
            Title = "The totals row",
            Image = "04-table.svg",
            Keywords = "total footer sum average percentage rate avg aggregate visible rows",
            Summary = "Numeric columns are summed; percentage and rate columns are averaged and "
                    + "marked `avg`.",
            Rules =
            [
                "The row covers the rows **currently visible**, so filtering or expanding a group recalculates it.",
                "A column counts as a rate when 60% or more of its cells carry a `%` sign, falling back to the heading's wording.",
                "Rate columns print the average with `avg` after it, so there is never a question which operation ran.",
                "The footer is opt-in per page, via `data-rpt-totals` — on a page of mixed reference tables a total under a text column is noise."
            ],
            Why = "This row was labelled \"Total\" and printed `sum / count` — the mean under a "
                + "label promising a total. Both halves are now true."
        },

        new()
        {
            Section = "Dashboards",
            Title = "What tables do on their own",
            Image = "04-table.svg",
            Keywords = "table sort filter slicer search group by csv export data bar collapse",
            Summary = "Any table inside a widget gets sorting, filtering, grouping, shading and "
                    + "export without being configured.",
            Rules =
            [
                "A column with between 2 and 12 repeating values becomes a **slicer** dropdown. Maximum four per table.",
                "Choosing a slicer value filters the other visuals on the page too.",
                "A column counts as numeric when at least 70% of its first twelve non-empty values parse as numbers.",
                "Numeric cells are shaded between the **visible** minimum and maximum, so the shading re-scales as you filter.",
                "**CSV** exports only the rows currently visible.",
                "Tables start collapsed so a page of six is readable before you choose one."
            ],
            Why = "All of it is client-side and additive. Remove the script and every page still "
                + "renders — the tables simply stop being interactive."
        },

        new()
        {
            Section = "Dashboards",
            Title = "Layouts, and who they are saved for",
            Image = "08-arrange.svg",
            Keywords = "layout drag drop resize move arrange tidy grid column span edit mode",
            Summary = "Card positions and sizes are stored on the server, not per browser.",
            Rules =
            [
                "Width is measured in **whole columns**, never pixels, so a card cannot leave a sliver of unusable track beside it.",
                "Empty cells are drawn as **Drop here** targets; dropping into one widens the card to fill it exactly.",
                "After any drop the grid re-packs: a hole is closed by pulling a later card back, and a ragged last row is evened out.",
                "Only an administrator can save an arrangement for everyone. Anyone else gets it for their session.",
                "**Shift** while dropping swaps two cards. Arrow keys move; **Alt** plus arrows resize; **Escape** clears a saved size."
            ],
            Why = "Saving layouts server-side is what makes a dashboard a shared artefact rather "
                + "than something that looks different on every desk."
        },

        // ============================= DATA ===============================
        new()
        {
            Section = "Data",
            Title = "Three routes in, one catalog out",
            Image = "09-data-in.svg",
            Keywords = "import upload storage folder sharepoint sync catalog pipeline publish refresh",
            Summary = "Upload, storage folder and shared link all write the same SQL tables, which "
                    + "one catalog reads.",
            Rules =
            [
                "Nothing is cached. Every page load re-reads and recomputes, which is why an import appears everywhere at once.",
                "There is no publish or refresh step, and no bundled sample data — every figure came from something somebody imported.",
                "Deleting a dataset is permanent, and nothing is re-imported on restart. A cleared database stays cleared.",
                "Sheets are matched to dashboards by their **original Excel tab name**, never by the stored table key, which always carries a workbook-specific prefix."
            ],
            Why = "Matching on the stored key never succeeded, so every page silently fell back to "
                + "dumping every sheet from every workbook. That is why the tab name is the key."
        },

        new()
        {
            Section = "Data",
            Title = "Sync, and why it needs no credentials",
            Image = "10-sync.svg",
            Keywords = "sharepoint onedrive sync link share anyone tenant client secret graph schedule",
            Summary = "A workbook shared as \"Anyone with the link\" is fetched over plain HTTPS. "
                    + "No tenant ID, no app registration.",
            Rules =
            [
                "Paste the link on **Import Data**. It is saved in SQL, survives restarts, and the scheduled sync reuses it.",
                "`SharePoint:AutoSyncMinutes` sets how often saved links are re-checked; 0 turns the schedule off.",
                "A scheduled run skips files unchanged since their last successful import, so it is cheap to run often.",
                "Several link shapes are handled: `?web=1` viewer links are corrected, `/:x:/g/` copy-links get `download=1`, `1drv.ms` short links pass through.",
                "Every run writes a row of history to SQL — when, who, what triggered it, how many rows, and the outcome.",
                "The `SharePoint` credentials in `appsettings.json` are an **optional fallback** for organisations whose policy forbids open links. They are not a setup step."
            ],
            Why = "A link that will not open is almost always the sharing audience: one set to "
                + "\"People in your organisation\" needs a sign-in. Re-sharing takes ten seconds "
                + "and needs nobody's permission, which is why that is what the error message says."
        },

        new()
        {
            Section = "Data",
            Title = "Multi-dataset visuals",
            Image = "06-builder.svg",
            Keywords = "multiple datasets combine union stack dataset column compare sheets",
            Summary = "A visual can read several datasets. They are stacked, not joined.",
            Rules =
            [
                "Rows are appended in the order the datasets were chosen; columns are the **union** of all their headers.",
                "A cell a sheet does not have is left **blank**, never guessed.",
                "A synthetic **Dataset** column names each row's source — renamed `Dataset 2` if a sheet already uses that name.",
                "One dataset behaves exactly as before, including not adding that column.",
                "A hard ceiling of 250,000 rows applies across the whole stack."
            ],
            Why = "There is no join key available between arbitrary worksheets, so a union is the "
                + "only honest combination. The Dataset column is what makes it useful rather than "
                + "merely bigger."
        },

        new()
        {
            Section = "Data",
            Title = "Calculated fields",
            Image = "16-formulas.svg",
            Keywords = "formula calculated field expression computed column derived",
            Summary = "A column computed from other columns of the same dataset, applied before "
                    + "anything else reads the data.",
            Rules =
            [
                "Defined in **Data Explorer → Formulas**, over other columns of the same dataset.",
                "Applied inside the read, so it reaches every chart, card, table, filter and field picker as an ordinary column. Nothing downstream knows it is a formula.",
                "The expanded-visual panel names which columns are calculated rather than imported.",
                "A formula that cannot be parsed is reported as such rather than silently producing blanks."
            ],
            Why = "Name them distinctly. Somebody will go looking for the column in the source "
                + "workbook and not find it, and the explanation panel only helps once they think "
                + "to open it."
        },

        new()
        {
            Section = "Data",
            Title = "Relationships between tables",
            Image = "15-relations.svg",
            Keywords = "relation join model view global relation external database link key cardinality",
            Summary = "Two mechanisms: one for tables in this database, one for tables in another.",
            Rules =
            [
                "**Model View**, inside DataFlow Studio, links tables on matching columns. A related table's fields then appear to visuals as \"Table > Column\".",
                "Drag a column onto a column in another table to create a relationship, or let it detect matching columns itself.",
                "**Global Relations** connects to a *different* SQL Server, lets you pick tables and join columns, and materialises the result locally — so the rest of the system reads it like any other dataset.",
                "Relationships are stored on the server, so a colleague opening the page sees the same model."
            ],
            Why = "Relationships used to live in browser storage, which made them invisible to "
                + "everyone except the person who drew them."
        },

        new()
        {
            Section = "Data",
            Title = "DataFlow Studio",
            Image = "14-dataflow.svg",
            Keywords = "dataflow studio steps transform filter remove rename pipeline query",
            Summary = "Reshape data for exploration without touching the dashboards.",
            Rules =
            [
                "Load a dataset, then apply steps: filter, remove columns, rename, add a column, top N.",
                "The steps list **is** the record of what you did — readable top to bottom.",
                "Delete a step in the middle and everything after it recalculates. Nothing is baked in.",
                "Pipelines and report layouts are saved on the server. Only an administrator can save them for everyone; anyone else keeps a local copy.",
                "Nothing here alters the imported tables — the original data is untouched."
            ],
            Why = "Keeping the steps visible and removable is the difference between a transform "
                + "you can audit and one you have to take on trust."
        },

        // ========================= ADMINISTRATION =========================
        new()
        {
            Section = "Administration",
            Title = "System health",
            Image = "11-health.svg",
            Admin = true,
            Accent = "indigo",
            Keywords = "health connection test sql directory sharepoint folder status diagnose broken",
            Summary = "Every connection the system depends on, checked in one request.",
            Rules =
            [
                "**Green** — live. **Amber** — an optional feature is switched off. **Red** — something that should work does not.",
                "Each card names the setting to change, so you are not hunting through `appsettings.json`.",
                "**Test connection** runs a real sync and reports exactly what came back.",
                "**Recent syncs** shows the last ten attempts, read from SQL rather than memory.",
                "The counts underneath follow the data through, each linking to the page that owns it."
            ],
            Why = "Every connection used to fail in its own place with its own wording, and some "
                + "failed silently by design — correct behaviour, and completely invisible. This "
                + "is the first page to open when somebody says the dashboard is broken."
        },

        new()
        {
            Section = "Administration",
            Title = "What is stored, and where",
            Image = "17-logs.svg",
            Admin = true,
            AdminOnly = true,
            Accent = "indigo",
            Keywords = "database tables sql storage session cache persistence log audit history",
            Summary = "Everything the application persists is in SQL. Two things deliberately are "
                    + "not.",
            Rules =
            [
                "In SQL: accounts, logs, layouts and in-page edits, DataFlow pipelines, Model View relationships, widgets, calculated fields, saved charts, imported sheets, sync links and sync history.",
                "**Not** in SQL: the session, which is in-process by design.",
                "**Not** in SQL: the per-file version markers used to skip unchanged files during a scheduled sync — a cache, not a record. After a restart the first run simply imports once, which is safe to repeat.",
                "The activity log records sign-ins with the route used, imports, role changes and sync tests.",
                "Sync failures are logged once rather than on every retry, so a broken schedule does not bury everything else."
            ],
            Why = "DataFlow pipelines and Model View relationships lived in browser storage, which "
                + "meant they were invisible to colleagues, lost on a cache clear and absent on "
                + "any other machine. Anything a second person needs to see belongs in SQL."
        },

        new()
        {
            Section = "Administration",
            Title = "First run",
            Image = "18-checklist.svg",
            Admin = true,
            AdminOnly = true,
            Accent = "indigo",
            Keywords = "install setup deploy first run checklist migration seed admin password",
            Summary = "In this order. Each step proves the one before it.",
            Rules =
            [
                "Confirm `ConnectionStrings:DefaultConnection` names the right database.",
                "Start the application — tables and migrations are created automatically.",
                "Set `SeedAdmin:Password` in user secrets or an environment variable, start the application once, then sign in with that administrator account.",
                "Open **System health**; SQL should be green.",
                "Import one workbook and confirm the dataset count rises.",
                "Open a dashboard and confirm the cards populate.",
                "Paste a shared link and press Sync, then press **Test connection**.",
                "Switch on company sign-in if you want it, and map your directory groups.",
                "Appoint roles on **Member roles**."
            ],
            Why = "If the database step is wrong nothing after it can work, and the health page "
                + "will already be naming the setting at fault. There is no built-in default "
                + "password, so nobody can sign in with one."
        },

        // ======================= TROUBLESHOOTING ==========================
        new()
        {
            Section = "Troubleshooting",
            Title = "Things that look like faults and are not",
            Image = "13-trouble.svg",
            Keywords = "error problem broken empty blank dash no data stale wrong missing column",
            Summary = "Most of these are the system reporting something true.",
            Rules =
            [
                "**\"Nothing to plot\"** — the filter matched no rows, and the message names the filter. A chart that renders an empty grey frame would be the fault; this is not.",
                "**A card showing —** — no numeric values in that column after filtering.",
                "**Everything red, \"No data\"** — nothing imported yet. Different from everything failing, which is why the word on the card still says so.",
                "**A figure looks stale** — nothing is cached, so the source data has not changed.",
                "**A column missing from the Excel file** — it is a calculated field; expand the visual and it says so.",
                "**A correct password refused** — the wrong sign-in route. The page names the one the account belongs to."
            ],
            Why = "The distinction worth holding on to: a message that explains itself is the "
                + "system working. Silence is the fault."
        }
    ];
}

/// <summary>One reference entry.</summary>
public sealed class Entry
{
    public string Section { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>File name inside wwwroot/images/guide.</summary>
    public string Image { get; set; } = "";

    /// <summary>
    /// Extra search terms. Somebody hunting for "RM" or "blank" will not
    /// search for the heading those happen to live under.
    /// </summary>
    public string Keywords { get; set; } = "";

    public string Summary { get; set; } = "";

    /// <summary>The rules. **bold** and `code` are converted in the view.</summary>
    public string[] Rules { get; set; } = [];

    /// <summary>The reasoning. Always optional reading.</summary>
    public string Why { get; set; } = "";

    public bool Admin { get; set; }
    public bool AdminOnly { get; set; }

    /// <summary>"teal" or "indigo".</summary>
    public string Accent { get; set; } = "teal";
}
