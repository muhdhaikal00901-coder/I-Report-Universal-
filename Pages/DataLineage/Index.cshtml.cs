using Microsoft.AspNetCore.Mvc;
using MIS.KPI.Models.Data;

namespace MIS.KPI.Pages.DataLineage;

public sealed class IndexModel : BasePageModel
{
    private readonly DataLineageService _lineage;

    public IndexModel(DataLineageService lineage)
    {
        _lineage = lineage;
    }

    /// <summary>Everything the page shows.</summary>
    public DataLineageGraph Data { get; private set; } = new();

    // Show the page.
    public async Task<IActionResult> OnGetAsync()
    {
        var denied = CheckAccess();
        if (denied is not null) return denied;

        Data = await _lineage.BuildAsync();
        return Page();
    }
}
