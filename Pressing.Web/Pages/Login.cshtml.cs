using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Pressing.Web.Services;

namespace Pressing.Web.Pages;

public sealed class LoginModel(PortalSupabaseService supabase) : PageModel
{
    [BindProperty] public string Email { get; set; } = string.Empty;
    [BindProperty] public string Password { get; set; } = string.Empty;
    public string? Feedback { get; private set; }

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToPage("/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Email) || string.IsNullOrWhiteSpace(Password))
        {
            Feedback = "Saisis ton adresse e-mail et ton mot de passe.";
            return Page();
        }

        try
        {
            var result = await supabase.SignInAsync(Email.Trim(), Password, cancellationToken);
            if (!result.Succeeded)
            {
                Feedback = result.Message;
                return Page();
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, result.UserId.ToString("D")),
                new(ClaimTypes.Name, Email.Trim()),
                new("access_token", result.AccessToken!),
                new("client_id", result.ClientId.ToString("D"))
            };
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
                new AuthenticationProperties
                {
                    IsPersistent = false,
                    AllowRefresh = false,
                    ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(result.ExpiresInSeconds)
                });
            return RedirectToPage("/Index");
        }
        catch (HttpRequestException ex)
        {
            Feedback = $"Le service Supabase est temporairement indisponible. {ex.Message}";
            return Page();
        }
    }
}
