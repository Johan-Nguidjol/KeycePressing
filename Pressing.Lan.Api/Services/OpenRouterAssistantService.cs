using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using MySqlConnector;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Client de l'API OpenRouter pour l'assistant IA avec support des appels d'outils métier.
/// </summary>
public sealed class OpenRouterAssistantService(
    IConfiguration configuration,
    IDataProtectionProvider protectionProvider,
    IHttpClientFactory httpClientFactory,
    DatabaseConnectionFactory database,
    AgentToolsExecutor agentTools)
{
    public const string DefaultModel = "openai/gpt-4o-mini";
    private const string EndpointUrl = "https://openrouter.ai/api/v1/chat/completions";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IDataProtector _protector = protectionProvider.CreateProtector("PressingPro.OpenRouterApiKey.v1");
    private readonly string _settingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PressingPro",
        "openrouter-settings.bin");

    public OpenRouterStatusDto GetStatus()
    {
        var (key, model) = LoadConfig(throwOnDecryptError: false);
        return new OpenRouterStatusDto(
            Configured: !string.IsNullOrWhiteSpace(key),
            Model: string.IsNullOrWhiteSpace(model) ? DefaultModel : model,
            MaskedKey: MaskKey(key));
    }

    public async Task SaveConfigAsync(string? apiKey, string? model, CancellationToken ct)
    {
        var (existingKey, existingModel) = LoadConfig(throwOnDecryptError: false);
        var finalKey = string.IsNullOrWhiteSpace(apiKey) ? existingKey : apiKey.Trim();
        var finalModel = string.IsNullOrWhiteSpace(model)
            ? (string.IsNullOrWhiteSpace(existingModel) ? DefaultModel : existingModel)
            : model.Trim();

        if (string.IsNullOrWhiteSpace(finalKey))
            throw new InvalidOperationException("Saisis une clé API OpenRouter valide (sk-or-...).");

        var payload = JsonSerializer.Serialize(new StoredOpenRouterConfig(finalKey, finalModel), JsonOptions);
        var directory = Path.GetDirectoryName(_settingsFile)!;
        Directory.CreateDirectory(directory);
        var protectedPayload = _protector.Protect(payload);
        var tmp = _settingsFile + ".tmp";
        await File.WriteAllTextAsync(tmp, protectedPayload, Encoding.UTF8, ct);
        File.Move(tmp, _settingsFile, overwrite: true);
    }

    public async Task<AssistantChatResponseDto> AskAsync(
        StaffSession user,
        string question,
        IReadOnlyList<AssistantChatTurnDto>? history,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException("Saisis une question pour l'assistant IA.");

        var (apiKey, model) = LoadConfig(throwOnDecryptError: true);
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("L'assistant IA OpenRouter n'est pas configuré. Demande à l'administrateur d'ajouter la clé API dans Paramètres > Assistant IA (OpenRouter).");

        var effectiveModel = string.IsNullOrWhiteSpace(model) ? DefaultModel : model;
        var contextSummary = await BuildBusinessContextAsync(user.IsAdmin, ct);
        var systemPrompt = BuildSystemPrompt(user, contextSummary);

        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };

        if (history is not null)
        {
            foreach (var turn in history.TakeLast(10))
            {
                if (string.IsNullOrWhiteSpace(turn.Content)) continue;
                var role = string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
                messages.Add(new { role, content = turn.Content.Trim() });
            }
        }

        messages.Add(new { role = "user", content = question.Trim() });

        var client = httpClientFactory.CreateClient("OpenRouter");
        var tools = AgentToolsExecutor.GetToolDefinitions(user.IsAdmin);
        var executedTools = new List<string>();
        var actions = new List<AssistantActionDto>();
        var allowTools = true;
        var usedModel = effectiveModel;

        for (var round = 0; round < 5; round++)
        {
            object payload = allowTools
                ? new
                {
                    model = effectiveModel,
                    messages,
                    tools,
                    tool_choice = "auto",
                    temperature = 0.3,
                    max_tokens = 1200
                }
                : new
                {
                    model = effectiveModel,
                    messages,
                    temperature = 0.4,
                    max_tokens = 900
                };

            using var request = new HttpRequestMessage(HttpMethod.Post, EndpointUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Headers.TryAddWithoutValidation("HTTP-Referer", "https://github.com/Johan-Nguidjol/KeycePressing");
            request.Headers.TryAddWithoutValidation("X-Title", "Keyce Pressing");
            request.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

            using var response = await client.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                var errDetail = ExtractOpenRouterError(body);
                if (allowTools
                    && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound
                    && (errDetail.Contains("tool", StringComparison.OrdinalIgnoreCase)
                        || errDetail.Contains("function", StringComparison.OrdinalIgnoreCase)
                        || errDetail.Contains("support", StringComparison.OrdinalIgnoreCase)))
                {
                    allowTools = false;
                    round--;
                    continue;
                }

                throw response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                        new InvalidOperationException("Clé API OpenRouter refusée (401). Vérifie la clé enregistrée dans Paramètres."),
                    HttpStatusCode.PaymentRequired =>
                        new InvalidOperationException("Crédits OpenRouter insuffisants (402). Vérifie ton solde sur openrouter.ai ou choisis un modèle gratuit (:free)."),
                    HttpStatusCode.TooManyRequests =>
                        new InvalidOperationException("Limite de requêtes OpenRouter atteinte (429). Réessaie dans quelques instants."),
                    _ => new InvalidOperationException($"Erreur OpenRouter ({(int)response.StatusCode}) : {errDetail}")
                };
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            usedModel = root.TryGetProperty("model", out var modelEl) ? modelEl.GetString() ?? effectiveModel : effectiveModel;

            if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                throw new InvalidOperationException("OpenRouter a renvoyé une réponse vide.");

            var first = choices[0];
            if (!first.TryGetProperty("message", out var msg))
                throw new InvalidOperationException("OpenRouter a renvoyé un message invalide.");

            if (allowTools
                && msg.TryGetProperty("tool_calls", out var toolCalls)
                && toolCalls.ValueKind == JsonValueKind.Array
                && toolCalls.GetArrayLength() > 0)
            {
                var assistantContent = msg.TryGetProperty("content", out var ac) && ac.ValueKind == JsonValueKind.String
                    ? ac.GetString()
                    : null;

                messages.Add(new
                {
                    role = "assistant",
                    content = assistantContent,
                    tool_calls = toolCalls.Clone()
                });

                foreach (var tc in toolCalls.EnumerateArray())
                {
                    var callId = tc.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                    var fn = tc.TryGetProperty("function", out var fnEl) ? fnEl : default;
                    var toolName = fn.ValueKind == JsonValueKind.Object && fn.TryGetProperty("name", out var nameEl)
                        ? nameEl.GetString() ?? ""
                        : "";
                    var argsJson = fn.ValueKind == JsonValueKind.Object && fn.TryGetProperty("arguments", out var argsEl)
                        ? (argsEl.ValueKind == JsonValueKind.String ? argsEl.GetString() ?? "{}" : argsEl.GetRawText())
                        : "{}";

                    var resultJson = await agentTools.ExecuteAsync(toolName, argsJson, user, actions, ct);
                    if (!string.IsNullOrWhiteSpace(toolName))
                        executedTools.Add(toolName);

                    messages.Add(new
                    {
                        role = "tool",
                        tool_call_id = callId,
                        name = toolName,
                        content = resultJson
                    });
                }

                continue;
            }

            var reply = msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String
                ? content.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(reply))
            {
                if (executedTools.Count > 0)
                    reply = $"Actions exécutées ({string.Join(", ", executedTools.Distinct())}).";
                else
                    throw new InvalidOperationException("OpenRouter a renvoyé une réponse vide.");
            }

            return new AssistantChatResponseDto(
                reply.Trim(),
                usedModel,
                executedTools.Distinct().ToList(),
                actions);
        }

        if (executedTools.Count > 0)
        {
            return new AssistantChatResponseDto(
                $"J'ai exécuté les actions suivantes : {string.Join(", ", executedTools.Distinct())}.",
                usedModel,
                executedTools.Distinct().ToList(),
                actions);
        }

        throw new InvalidOperationException("L'agent IA n'a pas terminé sa réponse dans le nombre d'étapes autorisé.");
    }

    private (string? ApiKey, string? Model) LoadConfig(bool throwOnDecryptError)
    {
        var envKey = configuration["OPENROUTER_API_KEY"] ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        var envModel = configuration["OPENROUTER_MODEL"] ?? Environment.GetEnvironmentVariable("OPENROUTER_MODEL");

        if (File.Exists(_settingsFile))
        {
            try
            {
                var unprotected = _protector.Unprotect(File.ReadAllText(_settingsFile, Encoding.UTF8));
                var stored = JsonSerializer.Deserialize<StoredOpenRouterConfig>(unprotected, JsonOptions);
                if (stored is not null)
                    return (string.IsNullOrWhiteSpace(stored.ApiKey) ? envKey : stored.ApiKey, stored.Model ?? envModel);
            }
            catch (CryptographicException)
            {
                if (throwOnDecryptError)
                    throw new InvalidOperationException("La clé OpenRouter enregistrée ne peut pas être déchiffrée par ce serveur. Saisis-la à nouveau dans Paramètres.");
            }
            catch (JsonException)
            {
                /* fallback env */
            }
        }

        return (envKey, envModel);
    }

    private async Task<string> BuildBusinessContextAsync(bool isAdmin, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        var sb = new StringBuilder();

        string businessName = "Keyce Pressing", currency = "FCFA";
        decimal expressSurcharge = 1000m;
        await using (var cmd = new MySqlCommand("SELECT business_name,currency_code,express_surcharge FROM pressing_settings WHERE id=1", connection))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (await r.ReadAsync(ct))
            {
                businessName = r.GetString(0);
                currency = r.GetString(1);
                expressSurcharge = r.GetDecimal(2);
            }
        }
        sb.AppendLine($"Établissement : {businessName} | Devise : {currency} | Supplément express : {expressSurcharge:0.##} {currency}");

        await using (var cmd = new MySqlCommand("""
            SELECT
              (SELECT COUNT(*) FROM clients),
              (SELECT COUNT(*) FROM tickets WHERE created_at>=CURDATE() AND created_at<DATE_ADD(CURDATE(),INTERVAL 1 DAY)),
              (SELECT COALESCE(SUM(quantity),0) FROM ticket_items WHERE status='Deposited'),
              (SELECT COALESCE(SUM(quantity),0) FROM ticket_items WHERE status='InProgress'),
              (SELECT COALESCE(SUM(quantity),0) FROM ticket_items WHERE status='Ready'),
              (SELECT COALESCE(SUM(quantity),0) FROM ticket_items WHERE expected_pickup_at<CURDATE() AND status<>'PickedUp'),
              (SELECT COUNT(*) FROM pickup_requests WHERE status IN ('Pending','Scheduled','PickedUpByCourier'))
            """, connection))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (await r.ReadAsync(ct))
            {
                sb.AppendLine($"Clients enregistrés : {r.GetInt64(0)}");
                sb.AppendLine($"Tickets déposés aujourd'hui : {r.GetInt64(1)}");
                sb.AppendLine($"Articles : {r.GetInt64(2)} déposés, {r.GetInt64(3)} en traitement, {r.GetInt64(4)} prêts à retirer, {r.GetInt64(5)} en retard");
                sb.AppendLine($"Commandes web / ramassages en cours : {r.GetInt64(6)}");
            }
        }

        var topServices = new List<string>();
        await using (var cmd = new MySqlCommand(
            "SELECT category, COALESCE(SUM(quantity),0) FROM ticket_items WHERE deposited_at>=DATE_SUB(CURDATE(),INTERVAL 30 DAY) GROUP BY category ORDER BY SUM(quantity) DESC LIMIT 5",
            connection))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
                topServices.Add($"{r.GetString(0)} ({r.GetInt64(1)} pièces)");
        }
        if (topServices.Count > 0)
            sb.AppendLine("Prestations populaires (30j) : " + string.Join(", ", topServices));

        var tariffs = new List<string>();
        await using (var cmd = new MySqlCommand("SELECT name, price FROM pricing_categories WHERE is_active=1 ORDER BY display_order, name LIMIT 12", connection))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
                tariffs.Add($"{r.GetString(0)}: {r.GetDecimal(1):0.##} {currency}");
        }
        if (tariffs.Count > 0)
            sb.AppendLine("Tarifs actifs : " + string.Join(", ", tariffs));

        if (isAdmin)
        {
            await using (var cmd = new MySqlCommand("""
                SELECT
                  COALESCE((SELECT SUM(amount) FROM payments WHERE paid_at>=DATE_SUB(CURDATE(),INTERVAL 7 DAY)),0),
                  COALESCE((SELECT SUM(amount) FROM cash_expenses WHERE spent_at>=DATE_SUB(CURDATE(),INTERVAL 7 DAY)),0)
                """, connection))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                if (await r.ReadAsync(ct))
                    sb.AppendLine($"Finance 7 derniers jours : encaissements {r.GetDecimal(0):0.##} {currency}, dépenses {r.GetDecimal(1):0.##} {currency}");
            }

            var unpaidReady = new List<string>();
            await using (var cmd = new MySqlCommand("""
                SELECT t.ticket_number, CONCAT(c.first_name,' ',c.last_name),
                       COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END
                       - COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0) AS balance
                FROM tickets t
                JOIN clients c ON c.id=t.client_id
                LEFT JOIN ticket_items i ON i.ticket_id=t.id
                GROUP BY t.id, t.ticket_number, c.first_name, c.last_name, t.is_express, t.express_surcharge
                HAVING balance>0
                ORDER BY t.created_at DESC
                LIMIT 5
                """, connection))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                while (await r.ReadAsync(ct))
                    unpaidReady.Add($"{r.GetString(0)} ({r.GetString(1)}: {r.GetDecimal(2):0.##} {currency})");
            }
            if (unpaidReady.Count > 0)
                sb.AppendLine("Derniers tickets avec solde dû : " + string.Join(", ", unpaidReady));
        }

        return sb.ToString();
    }

    internal static string BuildSystemPrompt(StaffSession user, string businessContext) => $"""
        Tu es l'Agent IA autonome de gestion du pressing (Keyce Pressing).
        Tu réponds toujours en français, de manière claire, concise, professionnelle et directement exploitable.
        Utilisateur connecté : {user.FullName} (rôle : {(user.IsAdmin ? "Administrateur" : "Employé")}).
        Date actuelle : {DateTime.Now:dd/MM/yyyy HH:mm}.

        Voici les données réelles actuelles du pressing :
        {businessContext}

        Capacités d'agent (outils disponibles) :
        - Rechercher des clients (`search_clients`), tickets (`search_tickets`), commandes prêtes/en retard/impayées (`get_ready_or_overdue_clients`), et commandes web (`list_pickup_requests`).
        - Envoyer réellement un e-mail de retrait prêt via SMTP iCloud (`send_ready_email`).
        - Préparer des liens cliquables WhatsApp (`prepare_whatsapp_reminder`) : chaque appel crée un bouton "Ouvrir WhatsApp" directement utilisable dans l'interface.
        - Passer les articles d'un ticket au statut Prêt (`mark_ticket_ready`), créer un client (`create_client`), planifier un ramassage web (`schedule_pickup_request`).
        - {(user.IsAdmin ? "En tant qu'Administrateur, tu peux aussi consulter la caisse (`get_finance_summary`) et enregistrer une dépense (`record_expense`)." : "L'utilisateur est Employé : tu n'as pas accès aux outils financiers ni aux montants de caisse.")}

        Règles strictes :
        - N'invente JAMAIS de numéro de ticket, nom de client, téléphone, e-mail ou montant : appelle d'abord les outils de recherche.
        - Quand l'utilisateur demande de relancer des clients (par e-mail ou WhatsApp), recherche d'abord les commandes concernées puis exécute `send_ready_email` et/ou `prepare_whatsapp_reminder` pour chacun.
        - Annonce clairement ce qui a été réellement exécuté vs ce qui a échoué (ex. client sans e-mail ou numéro invalide).
        """;

    internal static string? MaskKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var k = key.Trim();
        if (k.Length <= 10) return "****";
        return k[..6] + "..." + k[^4..];
    }

    private static string ExtractOpenRouterError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg))
                return msg.GetString() ?? body;
        }
        catch { }
        return string.IsNullOrWhiteSpace(body) ? "Réponse vide" : body;
    }

    private sealed record StoredOpenRouterConfig(string ApiKey, string Model);
}

public static class OpenRouterEndpoints
{
    public static void MapOpenRouterAssistantEndpoints(this WebApplication app)
    {
        app.MapGet("/api/admin/ai-settings", (HttpContext context, SessionService sessions, OpenRouterAssistantService ai) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            if (!user.IsAdmin) return Results.StatusCode(403);
            return Results.Ok(ai.GetStatus());
        });

        app.MapPut("/api/admin/ai-settings", async (OpenRouterConfigInput input, HttpContext context, SessionService sessions, OpenRouterAssistantService ai, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            if (!user.IsAdmin) return Results.StatusCode(403);

            try
            {
                await ai.SaveConfigAsync(input.ApiKey, input.Model, ct);
                return Results.Ok(ai.GetStatus());
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { message = ex.Message });
            }
        });

        app.MapGet("/api/assistant/status", (HttpContext context, SessionService sessions, OpenRouterAssistantService ai) =>
        {
            if (sessions.GetSession(context) is null) return Results.Unauthorized();
            var status = ai.GetStatus();
            return Results.Ok(new { status.Configured, status.Model });
        });

        app.MapGet("/api/assistant/conversations", async (HttpContext context, SessionService sessions, AssistantHistoryService historyService, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            return Results.Ok(await historyService.ListConversationsAsync(user.Id, ct));
        });

        app.MapGet("/api/assistant/conversations/{id:guid}", async (Guid id, HttpContext context, SessionService sessions, AssistantHistoryService historyService, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            var detail = await historyService.GetConversationAsync(user.Id, id, ct);
            return detail is null ? Results.NotFound() : Results.Ok(detail);
        });

        app.MapDelete("/api/assistant/conversations/{id:guid}", async (Guid id, HttpContext context, SessionService sessions, AssistantHistoryService historyService, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            return await historyService.DeleteConversationAsync(user.Id, id, ct) ? Results.NoContent() : Results.NotFound();
        });

        app.MapPost("/api/assistant/chat", async (AssistantChatInput input, HttpContext context, SessionService sessions, OpenRouterAssistantService ai, AssistantHistoryService historyService, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();

            try
            {
                var turns = input.History;
                if ((turns is null || turns.Count == 0) && input.ConversationId is { } convId && convId != Guid.Empty)
                    turns = await historyService.LoadRecentTurnsAsync(user.Id, convId, 10, ct);

                var reply = await ai.AskAsync(user, input.Question, turns, ct);
                var (savedConvId, convTitle) = await historyService.SaveExchangeAsync(user.Id, input.ConversationId, input.Question, reply, ct);
                return Results.Ok(reply with { ConversationId = savedConvId, ConversationTitle = convTitle });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: 503);
            }
            catch (TaskCanceledException)
            {
                return Results.Problem("Le service OpenRouter met trop de temps à répondre. Réessaie.", statusCode: 504);
            }
        });
    }
}

public sealed record OpenRouterStatusDto(bool Configured, string Model, string? MaskedKey);
public sealed record OpenRouterConfigInput(string? ApiKey, string? Model);
public sealed record AssistantChatTurnDto(string Role, string Content);
public sealed record AssistantChatInput(string Question, List<AssistantChatTurnDto>? History = null, Guid? ConversationId = null);
public sealed record AssistantChatResponseDto(
    string Reply,
    string Model,
    List<string>? ExecutedTools = null,
    List<AssistantActionDto>? Actions = null,
    Guid? ConversationId = null,
    string? ConversationTitle = null);
