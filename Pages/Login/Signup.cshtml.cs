using Microsoft.AspNetCore.Mvc;

namespace MIS.KPI.Pages.Login;

public sealed class SignupModel : BasePageModel
{
    private readonly UserStore _users;
    private readonly LogService _logs;

    public SignupModel(UserStore users, LogService logs)
    {
        _users = users;
        _logs = logs;
    }

    // Show the page.
    public IActionResult OnGet() => Page();

    // Handle the form post.
    public async Task<IActionResult> OnPostAsync(
        string username,
        string password,
        string confirmPassword,
        string fullName)
    {
        if (string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(password) ||
            string.IsNullOrWhiteSpace(fullName))
        {
            TempData["Error"] = "All fields are required.";
            return Page();
        }

        if (password != confirmPassword)
        {
            TempData["Error"] = "Passwords do not match.";
            return Page();
        }

        if (password.Length < 8)
        {
            TempData["Error"] = "Password must be at least 8 characters.";
            return Page();
        }

        if (!await _users.RegisterAsync(username.Trim(), password, fullName.Trim()))
        {
            TempData["Error"] = "Username already exists.";
            return Page();
        }

        _logs.Add(username, "Signup", "Login/Signup");
        TempData["Success"] = "Account created successfully. Please log in.";

        return RedirectToPage("/Login/Index");
    }
}
