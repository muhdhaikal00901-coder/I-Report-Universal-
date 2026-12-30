using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Import;

/// <summary>
/// Full-page "Transform Data" editor, navigated to from the pre-import
/// Navigator dialog's Transform Data button. The staged workbook and
/// current sheet/column selection travel client-side (IndexedDB, see
/// import-transform-storage.js) since they haven't been uploaded yet -
/// this page just renders the shell.
/// </summary>
public sealed class TransformModel : BasePageModel
{
    // Show the page.
    public IActionResult OnGet()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        if (!IsAdmin)
            return AdminRequired();

        return Page();
    }
}
