using Pressing.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHttpClient();
builder.Services.AddSingleton<SupabaseAppService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    application = "Pressing API",
    timestamp = DateTimeOffset.UtcNow
}));

app.MapGet("/api/auth/me", async (HttpContext context, SupabaseAppService supabase) =>
{
    var accessToken = GetBearerToken(context);
    if (accessToken is null)
    {
        return Results.Unauthorized();
    }

    var profile = await supabase.GetCurrentStaffAsync(accessToken, context.RequestAborted);
    return profile is null ? Results.Unauthorized() : Results.Ok(profile);
});

app.MapPost("/api/admin/users", async (
    CreateEmployeeRequest request,
    HttpContext context,
    SupabaseAppService supabase) =>
{
    var accessToken = GetBearerToken(context);
    if (accessToken is null)
    {
        return Results.Unauthorized();
    }

    var profile = await supabase.GetCurrentStaffAsync(accessToken, context.RequestAborted);
    if (profile is null)
    {
        return Results.Unauthorized();
    }

    if (!profile.IsAdministrator)
    {
        return Results.Forbid();
    }

    if (string.IsNullOrWhiteSpace(request.Email)
        || string.IsNullOrWhiteSpace(request.FullName)
        || request.TemporaryPassword is null
        || request.TemporaryPassword.Length < 8)
    {
        return Results.BadRequest(new { message = "Nom, e-mail et mot de passe temporaire (8 caractères minimum) requis." });
    }

    var result = await supabase.CreateEmployeeAsync(request, context.RequestAborted);
    return result.Succeeded
        ? Results.Created($"/api/admin/users/{result.UserId}", new { id = result.UserId, email = request.Email })
        : Results.Problem(result.Message, statusCode: result.StatusCode);
});

app.MapPost("/api/admin/clients/{clientId:guid}/portal-account", async (
    Guid clientId,
    CreateClientPortalAccountRequest request,
    HttpContext context,
    SupabaseAppService supabase) =>
{
    var accessToken = GetBearerToken(context);
    if (accessToken is null) return Results.Unauthorized();

    var profile = await supabase.GetCurrentStaffAsync(accessToken, context.RequestAborted);
    if (profile is null) return Results.Unauthorized();
    if (!profile.IsAdministrator) return Results.Forbid();
    if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
        return Results.BadRequest(new { message = "Saisis une adresse e-mail client valide." });

    var result = await supabase.CreateClientPortalAccountAsync(clientId, request.Email, context.RequestAborted);
    return result.Succeeded
        ? Results.Created($"/api/admin/clients/{clientId:D}/portal-account", new { email = result.Email, temporaryPassword = result.TemporaryPassword })
        : Results.Problem(result.Message, statusCode: result.StatusCode);
});

app.Run();

static string? GetBearerToken(HttpContext context)
{
    var header = context.Request.Headers.Authorization.ToString();
    const string prefix = "Bearer ";
    return header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        ? header[prefix.Length..].Trim()
        : null;
}

public sealed record CreateEmployeeRequest(string Email, string FullName, string TemporaryPassword);
public sealed record CreateClientPortalAccountRequest(string Email);
