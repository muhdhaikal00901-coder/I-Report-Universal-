using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MIS.KPI.Pages;

/// <summary>Shown by UseExceptionHandler("/Error") outside Development.</summary>
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public sealed class ErrorModel : PageModel
{
    // Show the page.
    public void OnGet()
    {
    }

    // The exception handler re-runs the failed request with its original
    // verb, so a crash during a form POST must render here too.
    public void OnPost()
    {
    }
}
