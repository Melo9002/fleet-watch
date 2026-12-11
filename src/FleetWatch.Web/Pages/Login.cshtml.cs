using System.Security.Claims;
using FleetWatch.Web.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace FleetWatch.Web.Pages;

[AllowAnonymous]
[EnableRateLimiting("Login")]
public sealed class LoginModel(OperatorAccounts accounts) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool AccessDenied { get; set; }

    public bool Error { get; private set; }

    public async Task<IActionResult> OnPostAsync(string? account, string? password)
    {
        var operatorAccount = accounts.Authenticate(account ?? "", password ?? "");
        if (operatorAccount is null)
        {
            Error = true;
            return Page();
        }

        var identity = new ClaimsIdentity(
            [new(ClaimTypes.Name, operatorAccount.Name), new(ClaimTypes.Role, operatorAccount.Role),
                new(OperatorAccounts.RevisionClaim, OperatorAccounts.Revision(operatorAccount))],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "/");
    }

    public async Task<IActionResult> OnPostSignOutAsync()
    {
        await HttpContext.SignOutAsync();
        return RedirectToPage("/Index");
    }
}
