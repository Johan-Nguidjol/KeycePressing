using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Pressing.Lan.Desktop.Services;

/// <summary>

/// Client HTTP pour communiquer avec l'API LAN KeycePressing (authentification, tickets, clients, etc.).

/// </summary>

public sealed class PressingApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string ConfigPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PressingProLan", "server.json");
    private static readonly string TrustedCertsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PressingProLan", "trusted-certs.json");
    private static readonly object CertStoreLock = new();
    private readonly HttpClient _http;
    public string ServerUrl { get; }
    public StaffSession? Session { get; private set; }

    public PressingApiClient(string serverUrl)
    {
        ServerUrl = serverUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new ArgumentException("Saisis une adresse de serveur valide, par exemple http://192.168.1.25:5071 ou https://192.168.1.25:5443.");

        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (req, cert, _, errors) =>
                ValidateServerCertificate(req.RequestUri, cert, errors)
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45), BaseAddress = new Uri(ServerUrl + "/") };
    }

    internal static bool ValidateServerCertificate(Uri? uri, X509Certificate2? cert, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (cert is null || uri is null) return false;
        if (DateTime.Now < cert.NotBefore || DateTime.Now > cert.NotAfter) return false;
        if (!cert.Subject.Contains("KeycePressingLAN", StringComparison.OrdinalIgnoreCase)) return false;

        // Trust-On-First-Use (TOFU) sur l'empreinte du certificat auto-signé du serveur LAN
        var key = $"{uri.Host.ToLowerInvariant()}:{uri.Port}";
        lock (CertStoreLock)
        {
            var store = LoadTrustedCerts();
            if (store.TryGetValue(key, out var expectedThumbprint))
                return string.Equals(expectedThumbprint, cert.Thumbprint, StringComparison.OrdinalIgnoreCase);

            store[key] = cert.Thumbprint;
            SaveTrustedCerts(store);
            return true;
        }
    }

    private static Dictionary<string, string> LoadTrustedCerts()
    {
        try
        {
            if (!File.Exists(TrustedCertsPath)) return new(StringComparer.OrdinalIgnoreCase);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(TrustedCertsPath), Json)
                   ?? new(StringComparer.OrdinalIgnoreCase);
        }
        catch { return new(StringComparer.OrdinalIgnoreCase); }
    }

    private static void SaveTrustedCerts(Dictionary<string, string> store)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(TrustedCertsPath)!);
        File.WriteAllText(TrustedCertsPath, JsonSerializer.Serialize(store, Json));
    }

    public static string LoadServerUrl()
    {
        try { return JsonDocument.Parse(File.ReadAllText(ConfigPath)).RootElement.GetProperty("serverUrl").GetString() ?? "http://127.0.0.1:5071"; }
        catch { return "http://127.0.0.1:5071"; }
    }
    public static void SaveServerUrl(string url)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new { serverUrl = url.Trim().TrimEnd('/') }, Json));
    }

    public async Task<SetupStatus> IsSetupRequiredAsync(CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
        using var response = await _http.GetAsync("api/auth/setup-required", timeoutCts.Token);
        await EnsureSuccessAsync(response, "Impossible de vérifier le rôle administrateur.", timeoutCts.Token);
        var result = await response.Content.ReadFromJsonAsync<SetupStatus>(Json, timeoutCts.Token);
        return result ?? new SetupStatus(false, true);
    }
    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try { using var response = await _http.PostAsync("api/auth/logout", null, ct); }
        catch { /* best-effort */ }
        finally { Session = null; _http.DefaultRequestHeaders.Authorization = null; }
    }
    public async Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/auth/change-password", new { currentPassword, newPassword }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible de changer le mot de passe.", ct);
    }
    public async Task ResetEmployeePasswordAsync(Guid id, string newPassword, CancellationToken ct = default)
    {
        using var response = await _http.PutAsJsonAsync("api/admin/employees/" + id + "/reset-password", new { newPassword }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible de réinitialiser le mot de passe.", ct);
    }
    public async Task ReactivateEmployeeAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await _http.PutAsync("api/admin/employees/" + id + "/reactivate", null, ct);
        await EnsureSuccessAsync(response, "Impossible de réactiver le compte employé.", ct);
    }
    public async Task<StaffSession> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/auth/login", new { email, password }, Json, ct);
        await EnsureSuccessAsync(response, "E-mail ou mot de passe incorrect.", ct);
        Session = await response.Content.ReadFromJsonAsync<StaffSession>(Json, ct) ?? throw new HttpRequestException("Réponse de connexion invalide.");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Session.Token);
        return Session;
    }
    public async Task<StaffSession> RegisterAsync(string name, string email, string password, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/auth/register", new { fullName = name, email, password }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible de créer ce compte.", ct);
        Session = await response.Content.ReadFromJsonAsync<StaffSession>(Json, ct) ?? throw new HttpRequestException("Réponse d’inscription invalide.");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Session.Token);
        return Session;
    }
    public async Task<StaffSession> ClaimFirstAdminAsync(CancellationToken ct = default)
    {
        using var response = await _http.PostAsync("api/auth/claim-first-admin", null, ct);
        await EnsureSuccessAsync(response, "Impossible de désigner ce compte administrateur.", ct);
        Session = await response.Content.ReadFromJsonAsync<StaffSession>(Json, ct) ?? throw new HttpRequestException("Réponse d’administration invalide.");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Session.Token);
        return Session;
    }
    public async Task<List<ClientRecord>> LoadClientsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<List<ClientRecord>>("api/clients", Json, ct) ?? [];
    public async Task<List<EmployeeRecord>> LoadEmployeesAsync(CancellationToken ct=default)=>
        await _http.GetFromJsonAsync<List<EmployeeRecord>>("api/admin/employees",Json,ct)??[];
    public async Task CreateEmployeeAsync(string email,string fullName,string password,CancellationToken ct=default)
    {
        using var response=await _http.PostAsJsonAsync("api/admin/employees",new{email,fullName,password},Json,ct);await EnsureSuccessAsync(response,"Impossible de créer le compte employé.",ct);
    }
    public async Task UpdateEmployeeAsync(Guid id,string email,string fullName,CancellationToken ct=default)
    {
        using var response=await _http.PutAsJsonAsync("api/admin/employees/"+id,new{email,fullName},Json,ct);await EnsureSuccessAsync(response,"Impossible de modifier le compte employé.",ct);
    }
    public async Task DeactivateEmployeeAsync(Guid id,CancellationToken ct=default)
    {
        using var response=await _http.DeleteAsync("api/admin/employees/"+id,ct);await EnsureSuccessAsync(response,"Impossible de désactiver le compte employé.",ct);
    }
    public async Task<BackupOverviewRecord> LoadBackupOverviewAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<BackupOverviewRecord>("api/admin/backups", Json, ct)
        ?? new BackupOverviewRecord(true, "18:00", 30, true, "", null, null, null, []);
    public async Task<BackupOverviewRecord> SaveBackupScheduleAsync(bool enabled, string time, int retentionDays, bool catchUpMissed, CancellationToken ct = default)
    {
        using var response = await _http.PutAsJsonAsync("api/admin/backups/schedule", new { enabled, time, retentionDays, catchUpMissed }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible d'enregistrer la planification de sauvegarde.", ct);
        return await response.Content.ReadFromJsonAsync<BackupOverviewRecord>(Json, ct)
               ?? throw new HttpRequestException("Réponse de planification invalide.");
    }
    public async Task<BackupCreatedRecord> CreateDatabaseBackupAsync(CancellationToken ct=default)
    {
        using var response=await _http.PostAsync("api/admin/backups",null,ct);await EnsureSuccessAsync(response,"Impossible de créer la sauvegarde MariaDB.",ct);return await response.Content.ReadFromJsonAsync<BackupCreatedRecord>(Json,ct)??throw new HttpRequestException("Réponse de sauvegarde invalide.");
    }
    public async Task<EmailServiceStatusRecord> LoadEmailServiceStatusAsync(CancellationToken ct=default)=>
        await _http.GetFromJsonAsync<EmailServiceStatusRecord>("api/admin/email-settings",Json,ct)??throw new HttpRequestException("Réponse de configuration e-mail invalide.");
    public async Task<List<AssistantInsightRecord>> LoadAssistantInsightsAsync(CancellationToken ct=default)=>
        await _http.GetFromJsonAsync<List<AssistantInsightRecord>>("api/assistant/insights",Json,ct)??[];
    public async Task<OpenRouterStatusRecord> LoadAiSettingsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<OpenRouterStatusRecord>("api/admin/ai-settings", Json, ct)
        ?? new OpenRouterStatusRecord(false, "openai/gpt-4o-mini", null);
    public async Task<OpenRouterStatusRecord> SaveAiSettingsAsync(string? apiKey, string? model, CancellationToken ct = default)
    {
        using var response = await _http.PutAsJsonAsync("api/admin/ai-settings", new { apiKey, model }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible d'enregistrer la configuration OpenRouter.", ct);
        return await response.Content.ReadFromJsonAsync<OpenRouterStatusRecord>(Json, ct)
               ?? new OpenRouterStatusRecord(true, model ?? "openai/gpt-4o-mini", null);
    }
    public async Task<AssistantStatusRecord> LoadAssistantStatusAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<AssistantStatusRecord>("api/assistant/status", Json, ct)
        ?? new AssistantStatusRecord(false, "openai/gpt-4o-mini");
    public async Task<AssistantChatResponseRecord> AskAssistantAsync(string question, List<AssistantChatTurnRecord>? history = null, Guid? conversationId = null, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/assistant/chat", new { question, history, conversationId }, Json, ct);
        await EnsureSuccessAsync(response, "L'assistant IA n'a pas pu répondre.", ct);
        return await response.Content.ReadFromJsonAsync<AssistantChatResponseRecord>(Json, ct)
               ?? throw new HttpRequestException("Réponse de l'assistant IA invalide.");
    }
    public async Task<List<AssistantConversationSummaryRecord>> LoadAssistantConversationsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<List<AssistantConversationSummaryRecord>>("api/assistant/conversations", Json, ct) ?? [];
    public async Task<AssistantConversationDetailRecord> LoadAssistantConversationAsync(Guid conversationId, CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<AssistantConversationDetailRecord>($"api/assistant/conversations/{conversationId}", Json, ct)
        ?? throw new HttpRequestException("Discussion introuvable.");
    public async Task DeleteAssistantConversationAsync(Guid conversationId, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"api/assistant/conversations/{conversationId}", ct);
        await EnsureSuccessAsync(response, "Impossible de supprimer cette discussion.", ct);
    }
    public async Task SaveEmailAppPasswordAsync(string appPassword,CancellationToken ct=default)
    {
        using var response=await _http.PutAsJsonAsync("api/admin/email-settings",new{appPassword},Json,ct);await EnsureSuccessAsync(response,"Impossible d’enregistrer le mot de passe iCloud.",ct);
    }
    public async Task SendTicketReadyEmailAsync(Guid ticketId,CancellationToken ct=default)
    {
        using var response=await _http.PostAsync("api/tickets/"+ticketId+"/notify-ready-email",null,ct);await EnsureSuccessAsync(response,"Impossible d’envoyer l’e-mail au client.",ct);
    }
    public async Task<DashboardSummary> LoadDashboardAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<DashboardSummary>("api/dashboard", Json, ct) ?? new(0,0,0,0,0,null,null,false);
    public async Task<ClientSummary> LoadClientSummaryAsync(Guid id,CancellationToken ct=default) =>
        await _http.GetFromJsonAsync<ClientSummary>("api/clients/"+id+"/summary",Json,ct) ?? new(0,0,0,0,0,0m);
    public async Task<ClientCreditResult> UpdateClientCreditAsync(Guid clientId, string action, decimal amount = 0m, int pointsToRedeem = 0, string? reason = null, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync($"api/clients/{clientId}/credits", new { action, amount, pointsToRedeem, reason }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible de mettre à jour la fidélité ou l'avoir.", ct);
        return await response.Content.ReadFromJsonAsync<ClientCreditResult>(Json, ct) ?? new(0, 0m);
    }
    public async Task<string> UploadItemPhotoAsync(string filePath, CancellationToken ct = default)
    {
        var bytes = await File.ReadAllBytesAsync(filePath, ct);
        var payload = new { fileName = Path.GetFileName(filePath), contentBase64 = Convert.ToBase64String(bytes) };
        using var response = await _http.PostAsJsonAsync("api/items/photos", payload, Json, ct);
        await EnsureSuccessAsync(response, "Impossible d'envoyer la photo vers le serveur.", ct);
        var res = await response.Content.ReadFromJsonAsync<PhotoUploadResponse>(Json, ct);
        return res?.PhotoPath ?? throw new HttpRequestException("Réponse photo invalide.");
    }
    public async Task<byte[]> LoadItemPhotoBytesAsync(Guid itemId, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"api/items/{itemId}/photo", ct);
        await EnsureSuccessAsync(response, "Photo introuvable sur le serveur.", ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
    public async Task<HttpsInfoRecord> LoadHttpsInfoAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<HttpsInfoRecord>("api/public/https-info", Json, ct)
        ?? new HttpsInfoRecord(5443, 5071, "", []);
    public async Task<LicenseStatusRecord> LoadLicenseStatusAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<LicenseStatusRecord>("api/license/status", Json, ct)
        ?? throw new HttpRequestException("Statut de licence indisponible.");
    public async Task<LicenseStatusRecord> ActivateLicenseAsync(string licenseKey, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/license/activate", new { licenseKey }, Json, ct);
        await EnsureSuccessAsync(response, "Activation de la licence impossible.", ct);
        return await response.Content.ReadFromJsonAsync<LicenseStatusRecord>(Json, ct)
               ?? throw new HttpRequestException("Réponse d'activation invalide.");
    }
    public async Task<LicenseStatusRecord> DeactivateLicenseAsync(CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync("api/admin/license", ct);
        await EnsureSuccessAsync(response, "Impossible de désactiver la licence.", ct);
        return await response.Content.ReadFromJsonAsync<LicenseStatusRecord>(Json, ct)
               ?? throw new HttpRequestException("Réponse de désactivation invalide.");
    }
    public async Task<List<DebtRecord>> LoadClientDebtsAsync(Guid id,CancellationToken ct=default)=>
        await _http.GetFromJsonAsync<List<DebtRecord>>("api/clients/"+id+"/debts",Json,ct)??[];
    public async Task<List<TicketSummary>> LoadTicketsAsync(string? query=null,string? status=null,DateTime? from=null,DateTime? to=null,CancellationToken ct=default)
    {
        var parts=new List<string>();if(!string.IsNullOrWhiteSpace(query))parts.Add("q="+Uri.EscapeDataString(query));if(!string.IsNullOrWhiteSpace(status))parts.Add("status="+Uri.EscapeDataString(status));if(from.HasValue)parts.Add("from="+from.Value.ToString("yyyy-MM-dd"));if(to.HasValue)parts.Add("to="+to.Value.ToString("yyyy-MM-dd"));
        var path="api/tickets"+(parts.Count>0?"?"+string.Join("&",parts):"");return await _http.GetFromJsonAsync<List<TicketSummary>>(path,Json,ct)??[];
    }
    public async Task<TicketReceiptRecord> LoadTicketReceiptAsync(Guid ticketId,CancellationToken ct=default)=>
        await _http.GetFromJsonAsync<TicketReceiptRecord>("api/tickets/"+ticketId+"/receipt",Json,ct)??throw new HttpRequestException("Ticket introuvable.");
    public async Task SaveClientAsync(ClientRecord? selected, ClientInput input, CancellationToken ct = default)
    {
        using var response = selected is null
            ? await _http.PostAsJsonAsync("api/clients", input, Json, ct)
            : await _http.PutAsJsonAsync($"api/clients/{selected.Id}", input, Json, ct);
        await EnsureSuccessAsync(response, "Impossible d’enregistrer cette fiche client.", ct);
    }
    public async Task DeleteClientAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"api/clients/{id}", ct);
        await EnsureSuccessAsync(response, "Impossible de supprimer cette fiche client.", ct);
    }
    public async Task<List<TariffRecord>> LoadTariffsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<List<TariffRecord>>("api/tariffs", Json, ct) ?? [];

    public async Task<PressingSettingsRecord> LoadPressingSettingsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<PressingSettingsRecord>("api/pressing-settings", Json, ct)
        ?? new PressingSettingsRecord("L’Atelier du Lavage", "", "", "FCFA", 1000m, true, true);

    public async Task<TicketCreated> CreateTicketAsync(CreateTicketRequest ticket, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/tickets", ticket, Json, ct);
        await EnsureSuccessAsync(response, "Impossible d’enregistrer le ticket.", ct);
        return await response.Content.ReadFromJsonAsync<TicketCreated>(Json, ct)
            ?? throw new HttpRequestException("Le ticket a été enregistré sans numéro de référence.");
    }

    public async Task<List<PhotoSearchRecord>> SearchByPhotoAsync(string hash, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/items/search-by-photo", new { hash }, Json, ct);
        await EnsureSuccessAsync(response, "Recherche photo impossible.", ct);
        return await response.Content.ReadFromJsonAsync<List<PhotoSearchRecord>>(Json, ct) ?? [];
    }

    public async Task<List<ItemStatusRecord>> LoadItemsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<List<ItemStatusRecord>>("api/items", Json, ct) ?? [];

    public async Task<ItemStatusUpdateResult> UpdateItemStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        using var response = await _http.PutAsJsonAsync("api/items/" + id + "/status", new { status }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible de mettre à jour le statut.", ct);
        return await response.Content.ReadFromJsonAsync<ItemStatusUpdateResult>(Json, ct) ?? new(false, false, null);
    }
    public async Task<ItemStatusUpdateResult> MarkTicketReadyAsync(Guid ticketId, CancellationToken ct = default)
    {
        using var response = await _http.PutAsync("api/tickets/" + ticketId + "/mark-ready", null, ct);
        await EnsureSuccessAsync(response, "Impossible de marquer le ticket prêt.", ct);
        return await response.Content.ReadFromJsonAsync<ItemStatusUpdateResult>(Json, ct) ?? new(false, false, null);
    }
    public async Task<List<PickupRequestRecord>> LoadPickupRequestsAsync(string? status = null, CancellationToken ct = default)
    {
        var path = string.IsNullOrWhiteSpace(status) ? "api/pickup-requests" : "api/pickup-requests?status=" + Uri.EscapeDataString(status);
        return await _http.GetFromJsonAsync<List<PickupRequestRecord>>(path, Json, ct) ?? [];
    }
    public async Task UpdatePickupStatusAsync(Guid id, string status, string? assignedCourier = null, CancellationToken ct = default)
    {
        using var response = await _http.PutAsJsonAsync("api/pickup-requests/" + id + "/status", new { status, assignedCourier }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible de mettre à jour la demande de ramassage.", ct);
    }
    public async Task<ConvertPickupResult> ConvertPickupToTicketAsync(Guid id, decimal amountPaid = 0m, string paymentMethod = "Cash", DateTime? expectedPickupAt = null, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/pickup-requests/" + id + "/convert-to-ticket", new { amountPaid, paymentMethod, expectedPickupAt }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible de convertir la demande en ticket.", ct);
        return await response.Content.ReadFromJsonAsync<ConvertPickupResult>(Json, ct) ?? throw new HttpRequestException("Réponse de conversion invalide.");
    }
    public async Task<StatsSummaryRecord> LoadStatsAsync(int days = 7, CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<StatsSummaryRecord>("api/stats?days=" + days, Json, ct)
        ?? new StatsSummaryRecord(days, 0m, 0m, 0m, [], [], []);
    public async Task DeleteExpenseAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync("api/expenses/" + id, ct);
        await EnsureSuccessAsync(response, "Impossible de supprimer la dépense.", ct);
    }
    public async Task DeleteTicketAsync(Guid id, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync("api/tickets/" + id, ct);
        await EnsureSuccessAsync(response, "Impossible d'annuler ce ticket.", ct);
    }
    public async Task MarkTicketPickedUpAsync(Guid id, bool force = false, CancellationToken ct = default)
    {
        using var response = await _http.PutAsync($"api/tickets/{id}/mark-picked-up?force={(force ? "true" : "false")}", null, ct);
        await EnsureSuccessAsync(response, "Impossible de marquer le ticket comme retiré.", ct);
    }
    public async Task<List<HistoryRecord>> LoadHistoryAsync(DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var query = "api/history";
        var parts = new List<string>();
        if (from.HasValue) parts.Add("from=" + Uri.EscapeDataString(from.Value.ToString("yyyy-MM-dd")));
        if (to.HasValue) parts.Add("to=" + Uri.EscapeDataString(to.Value.ToString("yyyy-MM-dd")));
        if (parts.Count > 0) query += "?" + string.Join("&", parts);
        return await _http.GetFromJsonAsync<List<HistoryRecord>>(query, Json, ct) ?? [];
    }
    public async Task<FinanceRecord> LoadFinanceAsync(DateTime date, CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<FinanceRecord>("api/finance?date=" + date.ToString("yyyy-MM-dd"), Json, ct)
        ?? new FinanceRecord(date,0,0,0,0,[],[]);
    public async Task CollectPaymentAsync(Guid ticketId, decimal amount, string method, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/tickets/" + ticketId + "/payments", new { amount, method }, Json, ct);
        await EnsureSuccessAsync(response, "Impossible d’enregistrer le paiement.", ct);
    }
    public async Task AddExpenseAsync(string category,string description,decimal amount,CancellationToken ct=default)
    {
        using var response=await _http.PostAsJsonAsync("api/expenses",new{category,description,amount},Json,ct);await EnsureSuccessAsync(response,"Impossible d’enregistrer la dépense.",ct);
    }
    public async Task SaveTariffAsync(TariffRecord? selected, TariffInputRecord input, CancellationToken ct = default)
    {
        using var response = selected is null
            ? await _http.PostAsJsonAsync("api/tariffs", input, Json, ct)
            : await _http.PutAsJsonAsync("api/tariffs/" + selected.Id, input, Json, ct);
        await EnsureSuccessAsync(response, "Impossible d’enregistrer le tarif.", ct);
    }
    public async Task SavePressingSettingsAsync(PressingSettingsRecord settings, CancellationToken ct = default)
    {
        using var response = await _http.PutAsJsonAsync("api/pressing-settings", settings, Json, ct);
        await EnsureSuccessAsync(response, "Impossible d’enregistrer les paramètres.", ct);
    }
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string fallback, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var message = root.TryGetProperty("message", out var msg) ? msg.GetString()
                : root.TryGetProperty("detail", out var detail) ? detail.GetString()
                : root.TryGetProperty("title", out var title) ? title.GetString() : null;
            throw new HttpRequestException(string.IsNullOrWhiteSpace(message) ? fallback : message);
        }
        catch (JsonException) { throw new HttpRequestException(fallback); }
    }
}

public sealed record SetupStatus(bool Required, bool RegistrationOpen);

public sealed record StaffSession(Guid Id, string Email, string FullName, bool IsAdmin, string Token, DateTimeOffset ExpiresAt);
public sealed record BackupCreatedRecord(string FileName,DateTime CreatedAt,string Directory);
public sealed record EmailServiceStatusRecord(string Sender,bool Configured,string Server,int Port);
public sealed record AssistantInsightRecord(string Category,string Title,string Details,string Priority);
public sealed record ClientInput(string LastName, string FirstName, string PhoneNumber, string? WhatsAppNumber, string? Email=null);
public sealed record ClientRecord(Guid Id, string LastName, string FirstName, string PhoneNumber, string? WhatsAppNumber, string? Email, DateTime CreatedAt)
{
    public string FullName => $"{FirstName} {LastName}";
}
public sealed record EmployeeRecord(Guid Id,string Email,string FullName,string Role,bool IsActive,DateTime CreatedAt)
{
    public string RoleLabel=>Role=="admin"?"Administrateur":"Employé";
    public string StatusLabel=>IsActive?"Actif":"Désactivé";
}






public sealed record TariffRecord(Guid Id, string Name, decimal Price, bool IsActive, int DisplayOrder)
{
    public string DisplayPrice => Price.ToString("N0") + " FCFA";
}
public sealed record PressingSettingsRecord(string BusinessName, string BusinessAddress, string BusinessPhone, string CurrencyCode, decimal ExpressSurcharge, bool ExpressEnabled, bool MultiplePickupDatesEnabled);
public sealed record CreateTicketRequest(Guid ClientId, bool IsExpress, decimal ExpressSurcharge, decimal AmountPaid, string PaymentMethod, IReadOnlyList<CreateTicketItemRequest> Items, string? Notes=null, decimal DiscountAmount=0m, string? DiscountReason=null, decimal CreditUsed=0m);
public sealed record CreateTicketItemRequest(string Category, string Description, int Quantity, decimal UnitPrice, DateTime ExpectedPickupAt, string? PhotoHash, IReadOnlyList<string>? Treatments=null, string? PhotoPath=null);
public sealed record TicketCreated(Guid TicketId, string TicketNumber, List<Guid> ItemIds, decimal Total);
public sealed record PhotoSearchRecord(Guid ItemId, string TicketNumber, string ClientName, string Category, string Description, string Status, DateTime ExpectedPickupAt, int Distance,int Quantity,List<string> Treatments)
{
    public string DisplayStatus => Status switch { "Deposited" => "Déposé", "InProgress" => "En traitement", "Ready" => "Prêt", "PickedUp" => "Retiré", _ => Status };
    public string TreatmentsLabel => string.Join(", ", Treatments ?? []);
    public string DistanceLabel => (64 - Distance).ToString() + "/64 bits proches";
}
public sealed record ItemStatusRecord(Guid Id, Guid TicketId, string TicketNumber, string ClientName, string Category, string Description, int Quantity, decimal UnitPrice, DateTime ExpectedPickupAt, string Status, bool HasPhoto,string PhoneNumber,string? WhatsAppNumber,string? Email,List<string> Treatments)
{
    public string TreatmentsLabel => string.Join(", ", Treatments ?? []);
    public string DisplayStatus => Status switch { "Deposited" => "Déposé", "InProgress" => "En traitement", "Ready" => "Prêt", "PickedUp" => "Retiré", _ => Status };
    public string HasPhotoLabel => HasPhoto ? "Oui" : "Non";
    public decimal LineTotal=>Quantity*UnitPrice;
    public string QuantityLabel=>Quantity.ToString()+" pièce(s)";
}
public sealed record HistoryRecord(long Id, DateTime OccurredAt, string OperationType, string Details, string TicketNumber, string ClientName, string UserName)
{
    public string DisplayType => OperationType switch { "Deposit" => "Dépôt", "Payment" => "Paiement", "StatusChanged" => "Changement de statut", _ => OperationType };
}
public sealed record DebtRecord(Guid TicketId, string TicketNumber, string ClientName, decimal Total, decimal Paid, decimal Balance)
{
    public string BalanceText => Balance.ToString("N0") + " FCFA";
}
public sealed record FinanceRecord(DateTime Date,decimal CollectedToday,decimal ExpensesToday,decimal TheoreticalCash,decimal OutstandingTotal,List<DebtRecord> Debts,List<ExpenseRecord> Expenses);
public sealed record ExpenseRecord(Guid Id,string Category,string Description,decimal Amount,DateTime SpentAt);
public sealed record DashboardSummary(long Clients,long TicketsToday,long ProcessingItems,long ReadyItems,long OverdueItems,decimal? CollectedToday,decimal? OutstandingTotal,bool IsAdmin);
public sealed record ClientSummary(long TicketCount,decimal TotalBilled,decimal TotalPaid,decimal Balance,int LoyaltyPoints=0,decimal CreditBalance=0m);
public sealed record ClientCreditResult(int LoyaltyPoints, decimal CreditBalance);
public sealed record HttpsInfoRecord(int HttpsPort, int HttpPort, string Thumbprint, List<string> Urls);
public sealed record LicenseStatusRecord(
    bool IsValid,
    string Status,
    string MachineId,
    string? LicenseId,
    string? CustomerName,
    string? Edition,
    DateTime? ExpiresAt,
    int? DaysRemaining,
    int? MaxWorkstations,
    string Message);
internal sealed record PhotoUploadResponse(string PhotoPath, long SizeBytes);
public sealed record TicketSummary(Guid Id,string TicketNumber,string ClientName,DateTime CreatedAt,decimal Total,decimal Paid,long ItemCount,string Statuses,DateTime? ExpectedPickupAt,string Notes)
{
    public decimal Balance=>Total-Paid;
    public string BalanceText=>Balance.ToString("N0")+" FCFA";
    public string DisplayStatuses=>Statuses.Replace("Deposited","Déposé").Replace("InProgress","En traitement").Replace("Ready","Prêt").Replace("PickedUp","Retiré");
}
public sealed record TicketReceiptRecord(Guid TicketId,string TicketNumber,DateTime CreatedAt,bool IsExpress,decimal ExpressSurcharge,string Notes,string ClientName,string ClientPhone,string BusinessName,string BusinessAddress,string BusinessPhone,string CurrencyCode,List<TicketReceiptItemRecord> Items,List<TicketReceiptPaymentRecord> Payments,decimal Total,decimal Paid,decimal Balance,decimal DiscountAmount=0m,string DiscountReason="",decimal CreditUsed=0m);
public sealed record TicketReceiptItemRecord(string Category,string Description,int Quantity,decimal UnitPrice,DateTime ExpectedPickupAt,string Status,List<string> Treatments)
{
    public string TreatmentsLabel => string.Join(", ", Treatments ?? []);
    public decimal LineTotal=>Quantity*UnitPrice;
    public string DisplayStatus=>Status switch{"Deposited"=>"Déposé","InProgress"=>"En traitement","Ready"=>"Prêt","PickedUp"=>"Retiré",_=>Status};
}
public sealed record TicketReceiptPaymentRecord(decimal Amount,string Method,DateTime PaidAt);
public sealed record TariffInputRecord(string Name, decimal Price, int DisplayOrder, bool IsActive);
public sealed record ItemStatusUpdateResult(bool TicketReady, bool AutoEmailSent, string? AutoEmailInfo);
public sealed record PickupRequestItemRecord(string Category, string Description, int Quantity, decimal UnitPrice, List<string> Treatments)
{
    public decimal LineTotal => Quantity * UnitPrice;
    public string TreatmentsLabel => string.Join(", ", Treatments ?? []);
}
public sealed record PickupRequestRecord(Guid Id, string RequestCode, string CustomerName, string PhoneNumber, string? WhatsAppNumber, string? Email, string PickupAddress, DateTime PreferredPickupAt, bool IsExpress, List<PickupRequestItemRecord> Items, decimal EstimatedTotal, string Notes, string Status, string? AssignedCourier, Guid? ClientId, Guid? TicketId, string? TicketNumber, DateTime CreatedAt)
{
    public string DisplayStatus => Status switch
    {
        "Pending" => "En attente",
        "Scheduled" => "Planifié",
        "PickedUpByCourier" => "Ramassé",
        "ConvertedToTicket" => "Ticket créé",
        "Cancelled" => "Annulé",
        _ => Status
    };
    public string EstimatedTotalText => EstimatedTotal.ToString("N0") + " FCFA";
    public int PieceCount => Items?.Sum(x => x.Quantity) ?? 0;
}
public sealed record ConvertPickupResult(Guid TicketId, string TicketNumber, Guid ClientId, decimal Total);
public sealed record DailyStatsPointRecord(DateTime Date, decimal Collected, decimal Expenses);
public sealed record PaymentMethodStatRecord(string Method, decimal Amount, long Count)
{
    public string MethodLabel => Method switch { "Cash" => "Espèces", "MobileMoney" => "Mobile Money", "BankTransfer" => "Virement", "Other" => "Autre", _ => Method };
    public string AmountText => Amount.ToString("N0") + " FCFA";
}
public sealed record TopClientStatRecord(string ClientName, long TicketCount, decimal TotalBilled)
{
    public string TotalBilledText => TotalBilled.ToString("N0") + " FCFA";
}
public sealed record StatsSummaryRecord(int Days, decimal TotalCollected, decimal TotalExpenses, decimal OutstandingTotal, List<DailyStatsPointRecord> DailySeries, List<PaymentMethodStatRecord> PaymentMethods, List<TopClientStatRecord> TopClients);
public sealed record OpenRouterStatusRecord(bool Configured, string Model, string? MaskedKey);
public sealed record AssistantStatusRecord(bool Configured, string Model);
public sealed record AssistantChatTurnRecord(string Role, string Content);
public sealed record AssistantActionRecord(string Type, string Label, string? Url);
public sealed record AssistantChatResponseRecord(
    string Reply,
    string Model,
    List<string>? ExecutedTools = null,
    List<AssistantActionRecord>? Actions = null,
    Guid? ConversationId = null,
    string? ConversationTitle = null);
public sealed record AssistantConversationSummaryRecord(
    Guid Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int MessageCount,
    string? LastPreview)
{
    public string MetaLabel => $"{UpdatedAt:dd/MM HH:mm} · {MessageCount} msg";
}
public sealed record AssistantStoredMessageRecord(
    Guid Id,
    string Role,
    string Content,
    string? Model,
    List<string> ExecutedTools,
    List<AssistantActionRecord> Actions,
    DateTime CreatedAt);
public sealed record AssistantConversationDetailRecord(
    Guid Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    List<AssistantStoredMessageRecord> Messages);
public sealed record BackupFileItemRecord(string FileName, DateTime CreatedAt, long SizeBytes)
{
    public string SizeLabel => SizeBytes >= 1024 * 1024 ? $"{SizeBytes / (1024.0 * 1024.0):0.0} Mo" : $"{Math.Max(1, SizeBytes / 1024)} Ko";
}
public sealed record BackupOverviewRecord(
    bool Enabled,
    string Time,
    int RetentionDays,
    bool CatchUpMissed,
    string BackupDirectory,
    DateTime? LastRunAt,
    string? LastStatus,
    DateTime? NextScheduledAt,
    List<BackupFileItemRecord> Files);
