using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;

namespace Pressing.Api.Services;

public sealed class SupabaseAppService(IConfiguration configuration, IHttpClientFactory clientFactory)
{
    private readonly HttpClient _http = clientFactory.CreateClient();
    private string ProjectUrl => configuration["Supabase:Url"]?.TrimEnd('/') ?? string.Empty;
    private string PublishableKey => configuration["Supabase:PublishableKey"] ?? string.Empty;
    private string AdminKey => configuration["SUPABASE_SECRET_KEY"]
        ?? configuration["SUPABASE_SERVICE_ROLE_KEY"]
        ?? string.Empty;

    public async Task<AppUserProfile?> GetCurrentStaffAsync(string accessToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ProjectUrl) || string.IsNullOrWhiteSpace(PublishableKey))
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ProjectUrl}/auth/v1/user");
        request.Headers.Add("apikey", PublishableKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var userDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!userDocument.RootElement.TryGetProperty("id", out var idElement)
            || !Guid.TryParse(idElement.GetString(), out var userId))
        {
            return null;
        }

        var profileUrl = $"{ProjectUrl}/rest/v1/app_users?select=id,email,full_name,role,is_active&id=eq.{userId:D}";
        using var profileRequest = new HttpRequestMessage(HttpMethod.Get, profileUrl);
        profileRequest.Headers.Add("apikey", PublishableKey);
        profileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var profileResponse = await _http.SendAsync(profileRequest, cancellationToken);
        if (!profileResponse.IsSuccessStatusCode)
        {
            return null;
        }

        using var profiles = JsonDocument.Parse(await profileResponse.Content.ReadAsStringAsync(cancellationToken));
        if (profiles.RootElement.ValueKind != JsonValueKind.Array || profiles.RootElement.GetArrayLength() == 0)
        {
            return null;
        }

        var profile = profiles.RootElement[0];
        var active = profile.GetProperty("is_active").GetBoolean();
        if (!active)
        {
            return null;
        }

        return new AppUserProfile(
            userId,
            profile.GetProperty("email").GetString() ?? string.Empty,
            profile.GetProperty("full_name").GetString() ?? string.Empty,
            profile.GetProperty("role").GetString() ?? "employee",
            active);
    }

    public async Task<CreateEmployeeResult> CreateEmployeeAsync(CreateEmployeeRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(AdminKey))
        {
            return CreateEmployeeResult.Failure(
                (int)HttpStatusCode.ServiceUnavailable,
                "Le service d’administration Supabase n’est pas configuré sur l’API.");
        }

        if (string.IsNullOrWhiteSpace(ProjectUrl))
        {
            return CreateEmployeeResult.Failure((int)HttpStatusCode.ServiceUnavailable, "L’URL Supabase n’est pas configurée.");
        }

        using var createRequest = CreateAdminRequest(HttpMethod.Post, $"{ProjectUrl}/auth/v1/admin/users");
        createRequest.Content = JsonContent.Create(new
        {
            email = request.Email.Trim(),
            password = request.TemporaryPassword,
            email_confirm = true,
            user_metadata = new { full_name = request.FullName.Trim() }
        });

        using var createResponse = await _http.SendAsync(createRequest, cancellationToken);
        var createBody = await createResponse.Content.ReadAsStringAsync(cancellationToken);
        if (!createResponse.IsSuccessStatusCode)
        {
            return CreateEmployeeResult.Failure((int)createResponse.StatusCode, ReadMessage(createBody, "La création du compte Auth a échoué."));
        }

        using var createdUser = JsonDocument.Parse(createBody);
        if (!createdUser.RootElement.TryGetProperty("id", out var idElement)
            || !Guid.TryParse(idElement.GetString(), out var userId))
        {
            return CreateEmployeeResult.Failure((int)HttpStatusCode.BadGateway, "Supabase n’a pas renvoyé l’identifiant du compte créé.");
        }

        using var profileRequest = CreateAdminRequest(HttpMethod.Post, $"{ProjectUrl}/rest/v1/app_users");
        profileRequest.Headers.TryAddWithoutValidation("Prefer", "return=minimal");
        profileRequest.Content = JsonContent.Create(new
        {
            id = userId,
            email = request.Email.Trim(),
            full_name = request.FullName.Trim(),
            role = "employee",
            is_active = true
        });

        using var profileResponse = await _http.SendAsync(profileRequest, cancellationToken);
        if (!profileResponse.IsSuccessStatusCode)
        {
            var detail = ReadMessage(await profileResponse.Content.ReadAsStringAsync(cancellationToken), "Le profil n’a pas pu être enregistré.");
            await DeleteAuthUserAsync(userId, cancellationToken);
            return CreateEmployeeResult.Failure((int)profileResponse.StatusCode, detail);
        }

        return CreateEmployeeResult.Success(userId);
    }

    public async Task<CreateClientPortalAccountResult> CreateClientPortalAccountAsync(Guid clientId, string email, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(AdminKey) || string.IsNullOrWhiteSpace(ProjectUrl))
            return CreateClientPortalAccountResult.Failure((int)HttpStatusCode.ServiceUnavailable,
                "Le service d’administration Supabase n’est pas configuré sur l’API.");

        using (var lookup = CreateAdminRequest(HttpMethod.Get,
                   $"{ProjectUrl}/rest/v1/client_accounts?select=user_id&client_id=eq.{clientId:D}"))
        using (var lookupResponse = await _http.SendAsync(lookup, cancellationToken))
        {
            if (!lookupResponse.IsSuccessStatusCode)
                return CreateClientPortalAccountResult.Failure((int)lookupResponse.StatusCode,
                    ReadMessage(await lookupResponse.Content.ReadAsStringAsync(cancellationToken), "La fiche client n’a pas pu être vérifiée."));
            using var linked = JsonDocument.Parse(await lookupResponse.Content.ReadAsStringAsync(cancellationToken));
            if (linked.RootElement.ValueKind == JsonValueKind.Array && linked.RootElement.GetArrayLength() > 0)
                return CreateClientPortalAccountResult.Failure((int)HttpStatusCode.Conflict, "Un compte portail est déjà lié à cette fiche client.");
        }

        var temporaryPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(10)) + "aA!7";
        using var createRequest = CreateAdminRequest(HttpMethod.Post, $"{ProjectUrl}/auth/v1/admin/users");
        createRequest.Content = JsonContent.Create(new
        {
            email = email.Trim(),
            password = temporaryPassword,
            email_confirm = true,
            user_metadata = new { account_type = "customer" }
        });

        using var createResponse = await _http.SendAsync(createRequest, cancellationToken);
        var createBody = await createResponse.Content.ReadAsStringAsync(cancellationToken);
        if (!createResponse.IsSuccessStatusCode)
            return CreateClientPortalAccountResult.Failure((int)createResponse.StatusCode,
                ReadMessage(createBody, "La création du compte client a échoué."));

        using var createdUser = JsonDocument.Parse(createBody);
        if (!createdUser.RootElement.TryGetProperty("id", out var idElement)
            || !Guid.TryParse(idElement.GetString(), out var userId))
            return CreateClientPortalAccountResult.Failure((int)HttpStatusCode.BadGateway,
                "Supabase n’a pas renvoyé l’identifiant du compte créé.");

        using var linkRequest = CreateAdminRequest(HttpMethod.Post, $"{ProjectUrl}/rest/v1/client_accounts");
        linkRequest.Headers.TryAddWithoutValidation("Prefer", "return=minimal");
        linkRequest.Content = JsonContent.Create(new { user_id = userId, client_id = clientId });
        using var linkResponse = await _http.SendAsync(linkRequest, cancellationToken);
        if (!linkResponse.IsSuccessStatusCode)
        {
            var message = ReadMessage(await linkResponse.Content.ReadAsStringAsync(cancellationToken), "L’association à la fiche client a échoué.");
            await DeleteAuthUserAsync(userId, cancellationToken);
            return CreateClientPortalAccountResult.Failure((int)linkResponse.StatusCode, message);
        }

        return CreateClientPortalAccountResult.Success(email.Trim(), temporaryPassword);
    }

    private HttpRequestMessage CreateAdminRequest(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("apikey", AdminKey);

        // Legacy service_role keys are JWTs and require Authorization as well.
        // New sb_secret keys are API keys and must be sent in apikey only.
        if (AdminKey.StartsWith("eyJ", StringComparison.Ordinal))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AdminKey);
        }

        return request;
    }

    private async Task DeleteAuthUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        using var request = CreateAdminRequest(HttpMethod.Delete, $"{ProjectUrl}/auth/v1/admin/users/{userId:D}");
        using var _ = await _http.SendAsync(request, cancellationToken);
    }

    private static string ReadMessage(string body, string fallback)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            foreach (var property in new[] { "msg", "message", "error_description", "error" })
            {
                if (document.RootElement.TryGetProperty(property, out var value)
                    && value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    return value.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
            // Keep a friendly fallback for non-JSON responses.
        }

        return fallback;
    }
}

public sealed record AppUserProfile(Guid Id, string Email, string FullName, string Role, bool IsActive)
{
    public bool IsAdministrator => string.Equals(Role, "admin", StringComparison.OrdinalIgnoreCase);
}

public sealed record CreateEmployeeResult(bool Succeeded, Guid? UserId, int StatusCode, string Message)
{
    public static CreateEmployeeResult Success(Guid id) => new(true, id, 201, "Compte employé créé.");
    public static CreateEmployeeResult Failure(int statusCode, string message) => new(false, null, statusCode, message);
}

public sealed record CreateClientPortalAccountResult(bool Succeeded, string? Email, string? TemporaryPassword, int StatusCode, string Message)
{
    public static CreateClientPortalAccountResult Success(string email, string password) =>
        new(true, email, password, 201, "Compte portail client créé.");
    public static CreateClientPortalAccountResult Failure(int statusCode, string message) =>
        new(false, null, null, statusCode, message);
}
