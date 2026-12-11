using System.Text.Json;
using FleetWatch.Web.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FleetWatch.Web.Pages;

[Authorize(Policy = "Administrator")]
public sealed class SettingsModel(DeploymentSettingsFile file) : PageModel
{
    [BindProperty] public EditableSettings? Values { get; set; }
    [TempData] public bool Saved { get; set; }
    public string? Error { get; private set; }

    public void OnGet()
    {
        if (file.IsConfigured)
        {
            try { Values = file.Read(); }
            catch (Exception error) when (IsSettingsError(error)) { Error = "SettingsInvalid"; }
        }
    }

    public IActionResult OnPost()
    {
        try
        {
            if (!ModelState.IsValid || Values is null || !file.IsConfigured)
            {
                Error = "SettingsInvalid";
            }
            else if (!file.Save(Values))
            {
                Values = file.Read();
                Error = "SettingsConflict";
            }
            else
            {
                Saved = true;
                return RedirectToPage();
            }
        }
        catch (Exception error) when (IsSettingsError(error))
        {
            Error = "SettingsInvalid";
        }
        return Page();
    }

    private static bool IsSettingsError(Exception error) =>
        error is InvalidOperationException or ArgumentException or JsonException or IOException or UnauthorizedAccessException;
}
