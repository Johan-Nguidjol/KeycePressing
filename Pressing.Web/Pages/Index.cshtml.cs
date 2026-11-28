using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Pressing.Core;
using Pressing.Web.Services;

namespace Pressing.Web.Pages;

[Authorize]
public sealed class IndexModel(PortalSupabaseService supabase) : PageModel
{
    [BindProperty] public string NewPassword { get; set; } = string.Empty;
    [BindProperty] public string ConfirmPassword { get; set; } = string.Empty;
    [TempData] public string? PasswordFeedback { get; set; }
    public PortalDashboard? Dashboard { get; private set; }
    public string? LoadError { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        var token = User.FindFirstValue("access_token");
        if (string.IsNullOrWhiteSpace(token)) return RedirectToPage("/Login");
        try
        {
            Dashboard = await supabase.GetDashboardAsync(token, cancellationToken);
            if (Dashboard?.Client is null) LoadError = "La fiche client associée à ce compte est introuvable.";
        }
        catch (HttpRequestException ex) { LoadError = ex.Message; }
        return Page();
    }

    public async Task<IActionResult> OnGetReceiptAsync(Guid ticketId, CancellationToken cancellationToken)
    {
        var token = User.FindFirstValue("access_token");
        if (string.IsNullOrWhiteSpace(token)) return Challenge();
        try
        {
            var dashboard = await supabase.GetDashboardAsync(token, cancellationToken);
            var ticket = dashboard?.Tickets.FirstOrDefault(x => x.Id == ticketId);
            if (dashboard?.Client is null || ticket is null) return NotFound();
            var receipt = new ReceiptDocument(
                dashboard.Client.FullName,
                dashboard.Client.PhoneNumber,
                ticket.TicketNumber,
                ticket.CreatedAt,
                ticket.IsExpress,
                ticket.TotalAmount,
                ticket.PaidAmount,
                ticket.Balance,
                ticket.Items.Select(item => new ReceiptLine(item.Category, item.Description, item.UnitPrice,
                    item.DepositedAt, item.ExpectedPickupAt, item.Status)).ToArray());
            var pdf = ReceiptPdfGenerator.Create(receipt);
            return File(pdf, "application/pdf", $"recu-{ticket.TicketNumber}.pdf");
        }
        catch (HttpRequestException) { return NotFound(); }
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToPage("/Login");
    }

    public async Task<IActionResult> OnPostChangePasswordAsync(CancellationToken cancellationToken)
    {
        if (NewPassword.Length < 8)
        {
            PasswordFeedback = "Le mot de passe doit contenir au moins 8 caractères.";
            return RedirectToPage();
        }
        if (!string.Equals(NewPassword, ConfirmPassword, StringComparison.Ordinal))
        {
            PasswordFeedback = "Les deux mots de passe ne correspondent pas.";
            return RedirectToPage();
        }

        var token = User.FindFirstValue("access_token");
        if (string.IsNullOrWhiteSpace(token)) return RedirectToPage("/Login");
        var result = await supabase.UpdatePasswordAsync(token, NewPassword, cancellationToken);
        PasswordFeedback = result.Message;
        return RedirectToPage();
    }
}
