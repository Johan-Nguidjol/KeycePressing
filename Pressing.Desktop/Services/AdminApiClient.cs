using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pressing.Desktop.Services;

/// <summary>
/// Calls the hosted Supabase Edge Function. Account administration no longer
/// depends on an API process running on this computer.
/// </summary>
public static class AdminApiClient
{
    private static readonly HttpClient HttpClient = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static string FunctionUrl =>
        $"{SupabaseAuthService.ProjectUrl.TrimEnd('/')}/functions/v1/admin-create-account";

    public static async Task<AdminApiResult> CreateEmployeeAsync(
        string accessToken,
        string fullName,
        string email,
        string temporaryPassword)
    {
        using var request = CreateRequest(accessToken, new
        {
            action = "create_employee",
            email,
            fullName,
            temporaryPassword
        });

        using var response = await HttpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        return response.IsSuccessStatusCode
            ? new AdminApiResult(true, "Le compte employé a été créé.")
            : new AdminApiResult(false, ReadError(body, response.StatusCode));
    }

    public static async Task<List<EmployeeAccount>> ListEmployeesAsync(string accessToken)
    {
        using var request = CreateRequest(accessToken, new { action = "list_employees" });
        using var response = await HttpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(ReadError(body, response.StatusCode));
        return JsonSerializer.Deserialize<List<EmployeeAccount>>(body, JsonOptions)
            ?? throw new HttpRequestException("Supabase n’a renvoyé aucune liste d’employés.");
    }

    public static async Task<AdminApiResult> UpdateEmployeeAsync(
        string accessToken, Guid employeeId, string fullName, string email, bool isActive)
    {
        using var request = CreateRequest(accessToken, new
        {
            action = "update_employee",
            employeeId,
            fullName,
            email,
            isActive
        });
        using var response = await HttpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        return response.IsSuccessStatusCode
            ? new AdminApiResult(true, "Le compte employé a été mis à jour.")
            : new AdminApiResult(false, ReadError(body, response.StatusCode));
    }

    public static async Task<AdminApiResult> DeleteEmployeeAsync(string accessToken, Guid employeeId)
    {
        using var request = CreateRequest(accessToken, new { action = "delete_employee", employeeId });
        using var response = await HttpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        return response.IsSuccessStatusCode
            ? new AdminApiResult(true, "Le compte employé a été supprimé. Son historique opérationnel est conservé.")
            : new AdminApiResult(false, ReadError(body, response.StatusCode));
    }

    public static async Task<PortalAccountApiResult> CreateClientPortalAccountAsync(
        string accessToken,
        Guid clientId,
        string email)
    {
        using var request = CreateRequest(accessToken, new
        {
            action = "create_client_portal_account",
            clientId,
            email
        });

        using var response = await HttpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        try
        {
            using var document = JsonDocument.Parse(body);
            if (response.IsSuccessStatusCode)
            {
                var emailValue = document.RootElement.GetProperty("email").GetString() ?? email;
                var password = document.RootElement.GetProperty("temporaryPassword").GetString() ?? string.Empty;
                return new PortalAccountApiResult(true, "Compte portail client créé.", emailValue, password);
            }

            return new PortalAccountApiResult(false, ReadError(body, response.StatusCode), null, null);
        }
        catch (JsonException)
        {
            return new PortalAccountApiResult(false, ReadError(body, response.StatusCode), null, null);
        }
    }

    private static HttpRequestMessage CreateRequest(string accessToken, object payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, FunctionUrl);
        request.Headers.Add("apikey", SupabaseAuthService.PublishableKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = JsonContent.Create(payload);
        return request;
    }

    private static string ReadError(string body, System.Net.HttpStatusCode statusCode)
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
            // Fall back to a readable HTTP error below.
        }

        return $"La création a échoué (HTTP {(int)statusCode}). Vérifie la connexion et le déploiement de la fonction Supabase.";
    }
}

public sealed record AdminApiResult(bool Succeeded, string Message);
public sealed record PortalAccountApiResult(bool Succeeded, string Message, string? Email, string? TemporaryPassword);
public sealed record EmployeeAccount(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("full_name")] string FullName,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("is_active")] bool IsActive,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt)
{
    public string StatusLabel => IsActive ? "Actif" : "Désactivé";
    public string CreatedAtLabel => CreatedAt.ToLocalTime().ToString("dd/MM/yyyy");
}
