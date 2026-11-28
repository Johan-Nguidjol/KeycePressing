using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Pressing.Desktop.Services;

public sealed class SupabaseAuthService
{
    private static readonly HttpClient HttpClient = new();
    public const string ProjectUrl = "https://czubggkzxwzlnqjvnzsa.supabase.co";
    public const string PublishableKey = "sb_publishable_sjnDxedg16nI2ohdwg3wSQ_CXcMVCas";

    public async Task<AuthResult> SignInAsync(string email, string password)
    {
        using var response = await SendAsync("auth/v1/token?grant_type=password", new
        {
            email,
            password
        });

        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            return AuthResult.Failure(ReadError(body, "Adresse e-mail ou mot de passe incorrect."));
        }

        using var document = JsonDocument.Parse(body);
        var accessToken = document.RootElement.TryGetProperty("access_token", out var token)
            ? token.GetString()
            : null;
        var userId = document.RootElement.TryGetProperty("user", out var user)
            && user.TryGetProperty("id", out var id)
                ? id.GetGuid()
                : (Guid?)null;

        return string.IsNullOrWhiteSpace(accessToken) || userId is null
            ? AuthResult.Failure("Supabase n’a pas renvoyé une session complète. Réessayez.")
            : AuthResult.Success(accessToken, userId.Value, "Connexion réussie.");
    }

    public async Task<StaffProfile?> GetStaffProfileAsync(string accessToken, Guid userId)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{ProjectUrl.TrimEnd('/')}/rest/v1/app_users?select=id,email,full_name,role,is_active&id=eq.{userId:D}");
        request.Headers.Add("apikey", PublishableKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await HttpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(ReadError(body, "Impossible de vérifier le profil utilisateur."));
        }

        using var document = JsonDocument.Parse(body);
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() == 0)
        {
            return null;
        }

        var profile = document.RootElement[0];
        return new StaffProfile(
            profile.GetProperty("id").GetGuid(),
            profile.GetProperty("email").GetString() ?? string.Empty,
            profile.GetProperty("full_name").GetString() ?? string.Empty,
            profile.GetProperty("role").GetString() ?? string.Empty,
            profile.GetProperty("is_active").GetBoolean());
    }

    public async Task<AuthResult> RecoverPasswordAsync(string email)
    {
        using var response = await SendAsync("auth/v1/recover", new { email });
        var body = await response.Content.ReadAsStringAsync();

        return response.IsSuccessStatusCode
            ? AuthResult.Success(null, "Si cette adresse possède un compte, un lien de réinitialisation vient d’être envoyé.")
            : AuthResult.Failure(ReadError(body, "L’envoi du lien de réinitialisation a échoué."));
    }

    private static async Task<HttpResponseMessage> SendAsync(string path, object payload)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ProjectUrl.TrimEnd('/')}/{path}");
        request.Headers.Add("apikey", PublishableKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = JsonContent.Create(payload);
        return await HttpClient.SendAsync(request);
    }

    private static string ReadError(string body, string fallback)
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
            // Keep the friendly fallback if the response isn't JSON.
        }

        return fallback;
    }
}

public sealed record AuthResult(bool Succeeded, string Message, string? AccessToken, Guid? UserId)
{
    public static AuthResult Success(string? accessToken, string message) => new(true, message, accessToken, null);
    public static AuthResult Success(string accessToken, Guid userId, string message) => new(true, message, accessToken, userId);
    public static AuthResult Failure(string message) => new(false, message, null, null);
}

public sealed record StaffProfile(Guid Id, string Email, string FullName, string Role, bool IsActive)
{
    public bool IsAdministrator => string.Equals(Role, "admin", StringComparison.OrdinalIgnoreCase);
}

public static class SupabaseSession
{
    public static string? AccessToken { get; set; }
}
