using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Help;

/// <summary>
/// The tutorial: five short lessons you work through with the system open in
/// another tab.
///
/// Rebuilt from a feature tour into a task walkthrough, because the two are
/// not the same document. A tour says "this is the Values well"; a walkthrough
/// says "drag budget_rm into Values, and you will know it worked when the bars
/// appear". Only the second one teaches anybody anything.
///
/// Every step therefore carries a Do and a Check. The Check matters more than
/// it looks: without it a reader who mis-clicks carries the mistake forward
/// through four more steps before noticing, and blames the system.
///
/// Reference material deliberately does NOT live here - it is in the Handbook
/// (/Help/Index). The two used to repeat each other, which meant a correction
/// had to be made twice and usually was not.
/// </summary>
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GuideModel : BasePageModel
{
    public bool ShowAdmin => IsAdmin || IsPic;

    public List<Lesson> Lessons { get; private set; } = new();

    /// <summary>Every step across every lesson, for the progress count.</summary>
    public int StepCount => Lessons.Sum(x => x.Steps.Count);

    public IActionResult OnGet()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        Lessons = All().Where(x => !x.Admin || ShowAdmin).ToList();
        return Page();
    }

    private static List<Lesson> All() =>
    [
        new()
        {
            Number = 1,
            Title = "Sign in and find your way",
            Minutes = 3,
            Blurb = "Two routes in, and one layout that every dashboard repeats.",
            Steps =
            [
                new()
                {
                    Title = "Choose the right sign-in",
                    Image = "01-signin.svg",
                    Do = "On the sign-in page, look at the two buttons above the username box. "
                       + "Pick **Company account** if you have a Windows login here; pick "
                       + "**Local account** if an administrator gave you a username for this system.",
                    Check = "The button you picked turns teal. If only one option shows, company "
                          + "sign-in is switched off on this server and local is your only route.",
                    Note = "A company account has no local password and a local account is unknown "
                         + "to the directory, so picking the wrong one refuses a perfectly correct "
                         + "password. The system will tell you which one the account belongs to."
                },
                new()
                {
                    Title = "Read the shape of a dashboard",
                    Image = "02-layout.svg",
                    Do = "Open **Dashboard** from the sidebar. Look top to bottom: cards, then "
                       + "charts and tables, then anything your own team built.",
                    Check = "You can name the three bands without scrolling back up. Every one of "
                          + "the six dashboards uses this order.",
                    Note = "The fiscal year selector at the top right changes every figure on the "
                         + "page. It opens on the year your imported data actually covers, not on "
                         + "today's date."
                }
            ]
        },

        new()
        {
            Number = 2,
            Title = "Read the numbers",
            Minutes = 4,
            Blurb = "What a card is claiming, and how to make it show its working.",
            Steps =
            [
                new()
                {
                    Title = "Tell the four card states apart",
                    Image = "03-card-states.svg",
                    Do = "Find one card of each colour on your dashboard. Read the **word** in the "
                       + "corner of each, not just the colour.",
                    Check = "You found a slate **Reference** card and can say why it has no target.",
                    Note = "Slate is not a failure. A plain count like \"KPI definitions: 41\" has "
                         + "nothing to be judged against, so claiming it is green would assert an "
                         + "achievement nobody measured."
                },
                new()
                {
                    Title = "Make a visual show its working",
                    Image = "05-explain.svg",
                    Do = "Press the small arrow on any chart or card header to expand it. Read the "
                       + "**Calculation** line.",
                    Check = "You can say which column the figure came from and which aggregation "
                          + "was applied.",
                    Note = "This is the fastest way to understand a dashboard somebody else built, "
                         + "and the quickest way to settle a number that gets questioned in a meeting."
                }
            ]
        },

        new()
        {
            Number = 3,
            Title = "Dig into a table",
            Minutes = 4,
            Blurb = "Sort, filter, group and export — and one footer rule worth knowing.",
            Steps =
            [
                new()
                {
                    Title = "Open a table and sort it",
                    Image = "04-table.svg",
                    Do = "Find a table and press the **arrow button** at the left of its toolbar. "
                       + "Then click a column heading.",
                    Check = "The rows reorder. Numbers sort as numbers even when written with "
                          + "commas, a percent sign or an RM prefix.",
                    Note = "Tables start collapsed on purpose, so a page of six tables is readable "
                         + "before you choose which one you want."
                },
                new()
                {
                    Title = "Filter, then export",
                    Image = "04-table.svg",
                    Do = "Use a slicer dropdown or the search box to narrow the rows, then press "
                       + "**CSV**.",
                    Check = "The downloaded file contains only the rows you could see — not the "
                          + "whole table.",
                    Note = "Choosing a slicer value also filters the other visuals on the page, so "
                         + "a chart and the table under it never disagree."
                },
                new()
                {
                    Title = "Read the totals row",
                    Image = "04-table.svg",
                    Do = "Scroll to the dark footer row of a table that has a percentage column.",
                    Check = "The percentage column reads something like **97.0% avg**, while a "
                          + "plain measure beside it shows a sum.",
                    Note = "Percentages are averaged rather than summed, because adding 90% to "
                         + "80% produces 170% of nothing. The row says `avg` so you never have "
                         + "to guess which it did."
                }
            ]
        },

        new()
        {
            Number = 4,
            Title = "Build your own chart",
            Minutes = 6,
            Blurb = "From an empty builder to a working visual on your dashboard.",
            Steps =
            [
                new()
                {
                    Title = "Pick one dataset, then add a second",
                    Image = "06-builder.svg",
                    Do = "Open **Dashboard Widget Builder**. Choose a dataset from the dropdown, "
                       + "then choose another one. Each appears as a chip.",
                    Check = "Two chips are listed and the preview says *2 datasets combined*.",
                    Note = "Several datasets are stacked into one table. An extra **Dataset** "
                         + "column names each row's source — put it on an axis or in the legend to "
                         + "compare one sheet against another."
                },
                new()
                {
                    Title = "Fill the two wells",
                    Image = "07-wells.svg",
                    Do = "Drag a text column into **X axis** and a number column into **Values**. "
                       + "Then add a second column to Values and change its calculation to Average.",
                    Check = "The preview redraws with two series, and the legend names them — "
                          + "\"Sum of budget_rm\" beside \"Average of actual_rm\".",
                    Note = "Each value keeps its own calculation, so one chart can show a sum "
                         + "beside an average. Cells that are not numbers are skipped, never "
                         + "counted as zero."
                },
                new()
                {
                    Title = "Narrow it, then save",
                    Image = "06-builder.svg",
                    Do = "Set a **Filter** and a **Top N**, give the visual a title, and save.",
                    Check = "The visual appears at the bottom of the dashboard you chose.",
                    Note = "If a filter matches nothing, the visual says **Nothing to plot** and "
                         + "names the filter rather than rendering an empty grey frame. That is "
                         + "the system working, not failing."
                }
            ]
        },

        new()
        {
            Number = 5,
            Title = "Arrange your dashboard",
            Minutes = 3,
            Blurb = "Move, resize and let the grid tidy itself.",
            Steps =
            [
                new()
                {
                    Title = "Drag a card into an empty space",
                    Image = "08-arrange.svg",
                    Do = "Turn on edit mode. Drag a card by its grip and drop it onto a dashed "
                       + "**Drop here** area.",
                    Check = "The card widens to fill that space exactly, and the dashed area is gone.",
                    Note = "Hold **Shift** while dropping onto another card to swap the two outright."
                },
                new()
                {
                    Title = "Resize, then tidy",
                    Image = "08-arrange.svg",
                    Do = "Drag a card's corner grip narrower, then press **Tidy layout** at the "
                       + "bottom right.",
                    Check = "The row closes up and finishes flush with the right-hand edge.",
                    Note = "Width is measured in whole columns, so a card can never leave a sliver "
                         + "of unusable space beside it. Arrangements save for everyone — if you "
                         + "are not an administrator, yours apply to this session only."
                }
            ]
        },

        // ---------------- admin lessons ----------------
        new()
        {
            Number = 6,
            Title = "Get data in",
            Minutes = 5,
            Admin = true,
            Accent = "indigo",
            Blurb = "Three routes, and the one that needs no setup at all.",
            Steps =
            [
                new()
                {
                    Title = "Import one workbook by hand",
                    Image = "09-data-in.svg",
                    Do = "Open **Import Data**, choose a workbook, pick the sheets you want, and "
                       + "import.",
                    Check = "The imported sheets appear in the list below, with row and column "
                          + "counts.",
                    Note = "All three routes — upload, storage folder, shared link — write the same "
                         + "SQL tables, so a synced sheet is indistinguishable from an uploaded one."
                },
                new()
                {
                    Title = "Connect a SharePoint workbook",
                    Image = "10-sync.svg",
                    Do = "In SharePoint or OneDrive press **Share**, set the audience to **Anyone "
                       + "with the link** with **Can view**, copy the link, paste it on the Import "
                       + "page and press Sync.",
                    Check = "The status reads *Ready — 1 link saved, no sign-in needed*, and the "
                          + "link is listed underneath.",
                    Note = "No tenant ID, no app registration, nothing to ask IT for. If a link "
                         + "will not open it is almost always the audience: one set to \"People in "
                         + "your organisation\" needs a sign-in, so re-share it."
                },
                new()
                {
                    Title = "Prove the whole pipeline",
                    Image = "11-health.svg",
                    Do = "Open **System health** and read the five cards, then press **Test "
                       + "connection**.",
                    Check = "SQL is green, and the test reports what actually came back from "
                          + "SharePoint.",
                    Note = "A wrong secret, a missing permission and an unshared file all fail "
                         + "differently. The message says which, so you never need the server log."
                }
            ]
        },

        new()
        {
            Number = 7,
            Title = "Look after the system",
            Minutes = 4,
            Admin = true,
            Accent = "indigo",
            Blurb = "Roles, formulas and knowing when something broke.",
            Steps =
            [
                new()
                {
                    Title = "Appoint a role",
                    Image = "12-roles.svg",
                    Do = "Open **Member roles** and change somebody from User to PIC.",
                    Check = "Their row updates, and the change applies on their very next page "
                          + "load — they do not have to sign out.",
                    Note = "With company sign-in on, the list also includes directory members who "
                         + "have never signed in, so a role can be appointed in advance. Job titles "
                         + "never grant access."
                },
                new()
                {
                    Title = "Add a calculated column",
                    Image = "16-formulas.svg",
                    Do = "Open **Data Explorer → Formulas**, name a field and give it an "
                       + "expression over other columns of the same dataset.",
                    Check = "The new column appears in the Widget Builder's field list like any "
                          + "other.",
                    Note = "It is applied when the data is read, so it reaches every chart, card, "
                         + "table and filter. Name it distinctly — somebody will go looking for it "
                         + "in the source workbook and not find it."
                },
                new()
                {
                    Title = "Know what happened and when",
                    Image = "17-logs.svg",
                    Do = "Open **Logs**, then go back to System health and read **Recent syncs**.",
                    Check = "You can answer \"when did this last work\" from either page.",
                    Note = "Both are written to SQL, so the history survives a restart. Sync "
                         + "failures are recorded once rather than on every retry, so a broken "
                         + "schedule does not bury everything else."
                }
            ]
        }
    ];
}

public sealed class Lesson
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Blurb { get; set; } = "";
    public int Minutes { get; set; }
    public List<Step> Steps { get; set; } = new();
    public bool Admin { get; set; }

    /// <summary>"teal" or "indigo".</summary>
    public string Accent { get; set; } = "teal";
}

public sealed class Step
{
    public string Title { get; set; } = "";

    /// <summary>File name inside wwwroot/images/guide.</summary>
    public string Image { get; set; } = "";

    /// <summary>The action. **bold** and `code` are converted in the view.</summary>
    public string Do { get; set; } = "";

    /// <summary>How the reader knows it worked. The part most tutorials omit.</summary>
    public string Check { get; set; } = "";

    /// <summary>The reasoning, for anyone who wants it. Safe to skip.</summary>
    public string Note { get; set; } = "";
}
