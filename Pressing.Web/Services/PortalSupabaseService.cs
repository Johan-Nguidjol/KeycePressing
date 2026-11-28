using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pressing.Web.Services;

public sealed class PortalSupabaseService(IConfiguration configuration, IHttpClientFactory clients)
{
    private readonly HttpClient _http = clients.CreateClient();
    private string ProjectUrl => (configuration["Supabase:Url"] ?? string.Empty).TrimEnd('/');
    private string PublishableKey => configuration["Supabase:PublishableKey"] ?? string.Empty;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PortalSignInResult> SignInAsync(string email, string password, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ProjectUrl}/auth/v1/token?grant_type=password");
        request.Headers.Add("apikey", PublishableKey);
        request.Content = JsonContent.Create(new { email, password });
        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode) return PortalSignInResult.Failure(ReadError(body, "Adresse e-mail ou mot de passe incorrect."));

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        var token = root.TryGetProperty("access_token", out var tokenValue) ? tokenValue.GetString() : null;
        var expiresIn = root.TryGetProperty("expires_in", out var expiresValue) ? expiresValue.GetInt32() : 3600;
        var userId = root.TryGetProperty("user", out var user)
            && user.TryGetProperty("id", out var idValue)
            && Guid.TryParse(idValue.GetString(), out var parsedId) ? parsedId : Guid.Empty;
        if (string.IsNullOrWhiteSpace(token) || userId == Guid.Empty)
            return PortalSignInResult.Failure("Supabase n’a pas renvoyé de session client valide.");

        using var linkRequest = CreateRequest(HttpMethod.Get,
            $"rest/v1/client_accounts?select=client_id&user_id=eq.{userId:D}", token);
        using var linkResponse = await _http.SendAsync(linkRequest, cancellationToken);
        var linkBody = await linkResponse.Content.ReadAsStringAsync(cancellationToken);
        if (!linkResponse.IsSuccessStatusCode)
            return PortalSignInResult.Failure(ReadError(linkBody, "Le compte client n’a pas pu être vérifié."));
        using var links = JsonDocument.Parse(linkBody);
        if (links.RootElement.ValueKind != JsonValueKind.Array || links.RootElement.GetArrayLength() == 0)
            return PortalSignInResult.Failure("Ce compte n’est pas associé à une fiche client. Contactez le pressing.");
        if (!Guid.TryParse(links.RootElement[0].GetProperty("client_id").GetString(), out var clientId))
            return PortalSignInResult.Failure("Le compte client n’est pas correctement associé.");

        return PortalSignInResult.Success(token, userId, clientId, Math.Max(60, expiresIn - 120));
    }

    public async Task<PortalDashboard?> GetDashboardAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Post, "rest/v1/rpc/get_customer_dashboard", accessToken);
        request.Content = JsonContent.Create(new { });
        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(ReadError(body, "Le portail n’a pas pu charger les données du client."));
        return JsonSerializer.Deserialize<PortalDashboard>(body, Json);
    }

    public async Task<(bool Succeeded, string Message)> UpdatePasswordAsync(string accessToken, string newPassword, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Put, "auth/v1/user", accessToken);
        request.Content = JsonContent.Create(new { password = newPassword });
        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return response.IsSuccessStatusCode
            ? (true, "Le mot de passe a été modifié.")
            : (false, ReadError(body, "La modification du mot de passe a échoué."));
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, $"{ProjectUrl}/{path}");
        request.Headers.Add("apikey", PublishableKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private static string ReadError(string body, string fallback)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            foreach (var name in new[] { "msg", "message", "error_description", "error" })
                if (json.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(value.GetString())) return value.GetString()!;
        }
        catch (JsonException) { }
        return fallback;
    }
}

public sealed record PortalSignInResult(bool Succeeded, string Message, string? AccessToken, Guid UserId, Guid ClientId, int ExpiresInSeconds)
{
    public static PortalSignInResult Success(string token, Guid userId, Guid clientId, int expiresIn) => new(true, "Connexion réussie.", token, userId, clientId, expiresIn);
    public static PortalSignInResult Failure(string message) => new(false, message, null, Guid.Empty, Guid.Empty, 0);
}

public sealed record PortalDashboard(
    [property: JsonPropertyName("client")] PortalClient? Client,
    [property: JsonPropertyName("totalAmount")] decimal TotalAmount,
    [property: JsonPropertyName("paidAmount")] decimal PaidAmount,
    [property: JsonPropertyName("balance")] decimal Balance,
    [property: JsonPropertyName("readyCount")] int ReadyCount,
    [property: JsonPropertyName("tickets")] List<PortalTicket> Tickets);

public sealed record PortalClient(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("firstName")] string FirstName,
    [property: JsonPropertyName("lastName")] string LastName,
    [property: JsonPropertyName("phoneNumber")] string PhoneNumber)
{ public string FullName => $"{FirstName} {LastName}"; }

public sealed record PortalTicket(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("ticketNumber")] string TicketNumber,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("isExpress")] bool IsExpress,
    [property: JsonPropertyName("totalAmount")] decimal TotalAmount,
    [property: JsonPropertyName("paidAmount")] decimal PaidAmount,
    [property: JsonPropertyName("balance")] decimal Balance,
    [property: JsonPropertyName("items")] List<PortalTicketItem> Items);

public sealed record PortalTicketItem(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("unitPrice")] decimal UnitPrice,
    [property: JsonPropertyName("depositedAt")] DateTimeOffset DepositedAt,
    [property: JsonPropertyName("expectedPickupAt")] DateTimeOffset ExpectedPickupAt,
    [property: JsonPropertyName("pickedUpAt")] DateTimeOffset? PickedUpAt,
    [property: JsonPropertyName("status")] string Status)
{
    public string StatusLabel => Status switch { "Deposited" => "Déposé", "InProgress" => "En traitement", "Ready" => "Prêt", "PickedUp" => "Retiré", _ => Status };
}
