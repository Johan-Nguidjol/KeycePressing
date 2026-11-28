using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pressing.Core;

namespace Pressing.Desktop.Services;

public sealed class PressingDataService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string ProjectUrl = "https://czubggkzxwzlnqjvnzsa.supabase.co";
    private const string PublishableKey = "sb_publishable_sjnDxedg16nI2ohdwg3wSQ_CXcMVCas";
    private readonly string _token;

    public PressingDataService(string accessToken) => _token = accessToken;

    public async Task<DashboardSnapshot> LoadDashboardAsync(bool isAdmin)
    {
        var clientsTask = GetAllAsync<ClientRow>("clients?select=id,last_name,first_name,phone_number,whatsapp_number,created_at&order=created_at.desc");
        var ticketsTask = GetAllAsync<TicketRow>("tickets?select=id,ticket_number,client_id,created_at,is_express&order=created_at.desc");
        var itemsTask = GetAllAsync<ItemRow>("ticket_items?select=id,ticket_id,category,description,unit_price,deposited_at,expected_pickup_at,picked_up_at,status&order=deposited_at.desc");
        var tariffsTask = GetAsync<List<TariffRow>>("pricing_categories?select=id,name,price,is_active,display_order&order=display_order.asc,name.asc");
        var settingsTask = GetAsync<List<SettingsRow>>("pressing_settings?select=express_surcharge,currency_code,business_name,business_address,business_phone,business_email,express_enabled,multiple_pickup_dates_enabled,show_tariff_on_home,debt_tracking_enabled&id=eq.1");
        var historyTask = GetAsync<List<HistoryRow>>("operation_history?select=id,ticket_id,operation_type,amount,occurred_at,details&order=occurred_at.desc&limit=8");
        await Task.WhenAll(clientsTask, ticketsTask, itemsTask, tariffsTask, settingsTask, historyTask);

        var clients = await clientsTask;
        var tickets = await ticketsTask;
        var items = await itemsTask;
        var tariffs = await tariffsTask;
        var settings = await settingsTask;
        var history = await historyTask;
        var clientLookup = clients.ToDictionary(x => x.Id);
        var ticketLookup = tickets.ToDictionary(x => x.Id);
        var recentHistory = history.Select(h =>
        {
            ticketLookup.TryGetValue(h.TicketId, out var ticket);
            ClientRow? client = null;
            if (ticket is not null) clientLookup.TryGetValue(ticket.ClientId, out client);
            var operation = h.OperationType switch
            {
                "Deposit" => "Dépôt",
                "Pickup" => "Retrait",
                "Payment" => "Paiement",
                "StatusChanged" => "Statut",
                _ => h.OperationType
            };
            return new HistoryDisplay(h.OccurredAt.ToLocalTime().ToString("dd/MM HH:mm"), client?.FullName ?? "Client", operation,
                h.Amount is null ? "—" : FormatMoney(h.Amount.Value), ticket?.TicketNumber ?? "—");
        }).ToList();

        var statusCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Deposited"] = items.Count(x => x.Status == "Deposited"),
            ["InProgress"] = items.Count(x => x.Status == "InProgress"),
            ["Ready"] = items.Count(x => x.Status == "Ready"),
            ["PickedUp"] = items.Count(x => x.Status == "PickedUp")
        };
        var activeTicketCount = items.Where(x => x.Status != "PickedUp").Select(x => x.TicketId).Distinct().Count();
        var appSettings = settings.FirstOrDefault() ?? SettingsRow.Default;
        var surcharge = appSettings.ExpressSurcharge;

        AdminDashboard? financials = null;
        if (isAdmin)
        {
            financials = await PostAsync<AdminDashboard>("rpc/get_admin_dashboard", new { p_day = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
        }

        return new DashboardSnapshot(clients, tickets, items, tariffs, recentHistory, statusCounts,
            activeTicketCount, surcharge, appSettings.CurrencyCode, appSettings, financials);
    }

    public Task<AdminDashboard> LoadAdminDashboardAsync() =>
        PostAsync<AdminDashboard>("rpc/get_admin_dashboard", new { p_day = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });

    public Task<List<TariffRow>> LoadTariffsAsync() =>
        GetAsync<List<TariffRow>>("pricing_categories?select=id,name,price,is_active,display_order&order=display_order.asc,name.asc");

    public async Task<SettingsRow> LoadPressingSettingsAsync() =>
        (await GetAsync<List<SettingsRow>>("pressing_settings?select=express_surcharge,currency_code,business_name,business_address,business_phone,business_email,express_enabled,multiple_pickup_dates_enabled,show_tariff_on_home,debt_tracking_enabled&id=eq.1"))
        .FirstOrDefault() ?? SettingsRow.Default;

    public async Task<List<ClientRow>> SearchClientsAsync(string query)
    {
        var pattern = Uri.EscapeDataString($"*{query.Trim()}*");
        var or = Uri.EscapeDataString($"(first_name.ilike.{Uri.UnescapeDataString(pattern)},last_name.ilike.{Uri.UnescapeDataString(pattern)},phone_number.ilike.{Uri.UnescapeDataString(pattern)})");
        var clients = await GetAsync<List<ClientRow>>($"clients?select=id,last_name,first_name,phone_number,whatsapp_number,created_at&or={or}&order=last_name.asc&limit=20");
        var ticketMatches = await GetAsync<List<TicketRow>>($"tickets?select=id,ticket_number,client_id,created_at,is_express&ticket_number=ilike.{pattern}&limit=20");
        if (ticketMatches.Count == 0) return clients;
        var ids = ticketMatches.Select(x => x.ClientId).Distinct().ToArray();
        var idFilter = Uri.EscapeDataString($"({string.Join(',', ids.Select(x => x.ToString("D")))})");
        var ticketClients = await GetAsync<List<ClientRow>>($"clients?select=id,last_name,first_name,phone_number,whatsapp_number,created_at&id=in.{idFilter}");
        return clients.Concat(ticketClients).DistinctBy(x => x.Id).Take(20).ToList();
    }

    public Task<List<ClientRow>> LoadClientsAsync() =>
        GetAllAsync<ClientRow>("clients?select=id,last_name,first_name,phone_number,whatsapp_number,created_at&order=last_name.asc,first_name.asc");

    public Task<ClientRow> CreateClientAsync(string lastName, string firstName, string phone, string? whatsapp) =>
        PostReturningAsync<ClientRow>("clients", new
        {
            last_name = lastName.Trim(), first_name = firstName.Trim(), phone_number = phone.Trim(),
            whatsapp_number = string.IsNullOrWhiteSpace(whatsapp) ? null : whatsapp.Trim()
        });

    public Task UpdateClientAsync(Guid clientId, string lastName, string firstName, string phone, string? whatsapp) =>
        PatchAsync($"clients?id=eq.{clientId:D}", new
        {
            last_name = lastName.Trim(),
            first_name = firstName.Trim(),
            phone_number = phone.Trim(),
            whatsapp_number = string.IsNullOrWhiteSpace(whatsapp) ? null : whatsapp.Trim()
        });

    public async Task DeleteClientAsync(Guid clientId)
    {
        try
        {
            await DeleteAsync($"clients?id=eq.{clientId:D}");
        }
        catch (HttpRequestException ex) when (ex.Message.Contains("foreign key", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("violates", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Cette fiche est liée à des tickets ou à d’autres enregistrements. Elle ne peut pas être supprimée afin de préserver l’historique.", ex);
        }
    }

    public async Task<ClientBalance> GetClientBalanceAsync(Guid clientId)
    {
        var rows = await PostAsync<List<ClientBalance>>("rpc/get_client_balance", new { p_client_id = clientId });
        return rows.FirstOrDefault() ?? new ClientBalance(0, 0, 0);
    }

    public async Task<List<OperationHistoryEntry>> LoadOperationHistoryAsync()
    {
        var historyTask = GetAllAsync<HistoryRow>(
            "operation_history?select=id,ticket_id,operation_type,amount,occurred_at,details&order=occurred_at.desc");
        var ticketsTask = GetAllAsync<TicketRow>(
            "tickets?select=id,ticket_number,client_id,created_at,is_express");
        var clientsTask = GetAllAsync<ClientRow>(
            "clients?select=id,last_name,first_name,phone_number,whatsapp_number,created_at");
        await Task.WhenAll(historyTask, ticketsTask, clientsTask);

        var tickets = (await ticketsTask).ToDictionary(row => row.Id);
        var clients = (await clientsTask).ToDictionary(row => row.Id);
        return (await historyTask).Select(row =>
        {
            tickets.TryGetValue(row.TicketId, out var ticket);
            ClientRow? client = null;
            if (ticket is not null) clients.TryGetValue(ticket.ClientId, out client);

            var details = FormatOperationDetails(row.OperationType, row.Details);
            return new OperationHistoryEntry(row.OccurredAt, row.OperationType,
                OperationLabel(row.OperationType), client?.FullName ?? "Client supprimé",
                ticket?.TicketNumber ?? "—", row.Amount, details);
        }).ToList();
    }

    public async Task<List<PaymentHistoryEntry>> LoadPaymentHistoryAsync()
    {
        var paymentsTask = GetAllAsync<PaymentRow>(
            "payments?select=id,ticket_id,amount,currency_code,paid_at,method&order=paid_at.desc");
        var ticketsTask = GetAllAsync<TicketRow>(
            "tickets?select=id,ticket_number,client_id,created_at,is_express");
        var clientsTask = GetAllAsync<ClientRow>(
            "clients?select=id,last_name,first_name,phone_number,whatsapp_number,created_at");
        await Task.WhenAll(paymentsTask, ticketsTask, clientsTask);

        var tickets = (await ticketsTask).ToDictionary(row => row.Id);
        var clients = (await clientsTask).ToDictionary(row => row.Id);
        return (await paymentsTask).Select(row =>
        {
            tickets.TryGetValue(row.TicketId, out var ticket);
            ClientRow? client = null;
            if (ticket is not null) clients.TryGetValue(ticket.ClientId, out client);
            return new PaymentHistoryEntry(row.PaidAt, client?.FullName ?? "Client supprimé",
                ticket?.TicketNumber ?? "—", row.Amount, row.Method, row.CurrencyCode);
        }).ToList();
    }

    private static string OperationLabel(string operationType) => operationType switch
    {
        "Deposit" => "Dépôt",
        "StatusChanged" => "Statut modifié",
        "Pickup" => "Retrait",
        "Payment" => "Paiement",
        _ => operationType
    };

    private static string FormatOperationDetails(string operationType, JsonElement details)
    {
        string Read(string key) => details.ValueKind == JsonValueKind.Object
            && details.TryGetProperty(key, out var value)
                ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString()
                : string.Empty;

        if (operationType == "Deposit")
        {
            var category = Read("category");
            var description = Read("description");
            return string.IsNullOrWhiteSpace(description) ? category : $"{category} — {description}";
        }
        if (operationType == "StatusChanged")
            return $"{StatusLabel(Read("from"))} → {StatusLabel(Read("to"))}";
        if (operationType == "Payment") return $"Mode : {Read("method")}";
        return string.Empty;
    }

    private static string StatusLabel(string status) => status switch
    {
        "Deposited" => "Déposé",
        "InProgress" => "En traitement",
        "Ready" => "Prêt",
        "PickedUp" => "Retiré",
        _ => status
    };

    public async Task<ReceiptDocument> GetTicketReceiptAsync(Guid ticketId)
    {
        var receipt = await PostAsync<ReceiptData>("rpc/get_ticket_receipt", new { p_ticket_id = ticketId });
        var settings = (await GetAsync<List<SettingsRow>>("pressing_settings?select=business_name,business_address,business_phone,business_email,express_surcharge,currency_code,express_enabled,multiple_pickup_dates_enabled,show_tariff_on_home,debt_tracking_enabled&id=eq.1")).FirstOrDefault()
            ?? SettingsRow.Default;
        return new ReceiptDocument(receipt.ClientName, receipt.ClientPhone, receipt.TicketNumber,
            receipt.CreatedAt, receipt.IsExpress, receipt.TotalAmount, receipt.PaidAmount, receipt.Balance,
            receipt.Items.Select(item => new ReceiptLine(item.Category, item.Description, item.UnitPrice,
                item.DepositedAt, item.ExpectedPickupAt, item.Status)).ToArray(),
            settings.BusinessName, settings.BusinessAddress, settings.BusinessPhone, settings.BusinessEmail);
    }

    public async Task<string> CreateTicketAsync(Guid clientId, bool isExpress, IReadOnlyList<NewTicketItem> items, decimal amountPaid, string paymentMethod)
    {
        if (items.Count == 0) throw new InvalidOperationException("Ajoute au moins un article au ticket.");
        var ticket = await PostReturningAsync<TicketRow>("tickets", new { ticket_number = "", client_id = clientId, is_express = isExpress });
        try
        {
            await PostAsync("ticket_items", items.Select(i => new
            {
                ticket_id = ticket.Id,
                category = i.Category,
                description = i.Description,
                unit_price = i.UnitPrice,
                expected_pickup_at = i.ExpectedPickupAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                status = "Deposited"
            }).ToArray());

            if (amountPaid > 0)
            {
                await RecordPaymentAsync(ticket.Id, amountPaid, paymentMethod);
            }
        }
        catch
        {
            await DeleteAsync($"tickets?id=eq.{ticket.Id:D}");
            throw;
        }
        return ticket.TicketNumber;
    }

    public Task UpdateItemStatusAsync(Guid itemId, string status) =>
        PatchAsync($"ticket_items?id=eq.{itemId:D}", new { status });

    public async Task SaveTariffAsync(Guid? id, string name, decimal price, bool isActive, int displayOrder)
    {
        var value = new { name, price, is_active = isActive, display_order = displayOrder,
            updated_at = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) };
        if (id is null)
            await PostAsync("pricing_categories", value);
        else
            await PatchAsync($"pricing_categories?id=eq.{id.Value:D}", value);
    }

    public Task SaveExpressSurchargeAsync(decimal amount) =>
        PatchAsync("pressing_settings?id=eq.1", new { express_surcharge = amount,
            updated_at = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) });

    public Task SavePressingSettingsAsync(SettingsRow settings) =>
        PatchAsync("pressing_settings?id=eq.1", new
        {
            business_name = settings.BusinessName.Trim(),
            business_address = settings.BusinessAddress.Trim(),
            business_phone = settings.BusinessPhone.Trim(),
            business_email = settings.BusinessEmail.Trim(),
            express_surcharge = settings.ExpressSurcharge,
            express_enabled = settings.ExpressEnabled,
            multiple_pickup_dates_enabled = settings.MultiplePickupDatesEnabled,
            show_tariff_on_home = settings.ShowTariffOnHome,
            debt_tracking_enabled = settings.DebtTrackingEnabled,
            updated_at = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
        });

    public async Task<byte[]> ExportDataBackupAsync()
    {
        var clientsTask = GetAllAsync<JsonElement>("clients?select=*&order=created_at.asc");
        var ticketsTask = GetAllAsync<JsonElement>("tickets?select=*&order=created_at.asc");
        var itemsTask = GetAllAsync<JsonElement>("ticket_items?select=*&order=deposited_at.asc");
        var paymentsTask = GetAllAsync<JsonElement>("payments?select=*&order=paid_at.asc");
        var tariffsTask = GetAllAsync<JsonElement>("pricing_categories?select=*&order=display_order.asc");
        var settingsTask = GetAllAsync<JsonElement>("pressing_settings?select=*&id=eq.1");
        var historyTask = GetAllAsync<JsonElement>("operation_history?select=*&order=occurred_at.asc");
        await Task.WhenAll(clientsTask, ticketsTask, itemsTask, paymentsTask, tariffsTask, settingsTask, historyTask);

        var backup = new
        {
            application = "Pressing Pro",
            backupVersion = 1,
            createdAt = DateTimeOffset.Now,
            clients = await clientsTask,
            tickets = await ticketsTask,
            ticketItems = await itemsTask,
            payments = await paymentsTask,
            pricingCategories = await tariffsTask,
            pressingSettings = await settingsTask,
            operationHistory = await historyTask
        };
        return JsonSerializer.SerializeToUtf8Bytes(backup, new JsonSerializerOptions(Json) { WriteIndented = true });
    }

    public async Task RecordPaymentAsync(Guid ticketId, decimal amount, string method)
    {
        await PostAsync<Guid>("rpc/record_ticket_payment", new { p_ticket_id = ticketId, p_amount = amount, p_method = method });
    }

    private async Task<T> GetAsync<T>(string path)
    {
        using var response = await SendAsync(HttpMethod.Get, path);
        return await ReadAsync<T>(response);
    }

    private async Task<List<T>> GetAllAsync<T>(string path)
    {
        const int pageSize = 500;
        var all = new List<T>();
        for (var offset = 0; offset < 50_000; offset += pageSize)
        {
            using var request = CreateRequest(HttpMethod.Get, path);
            request.Headers.Range = new RangeHeaderValue(offset, offset + pageSize - 1);
            using var response = await Http.SendAsync(request);
            var page = await ReadAsync<List<T>>(response);
            all.AddRange(page);
            if (page.Count < pageSize) return all;
        }
        throw new HttpRequestException("La base contient plus de 50 000 lignes chargées à la fois. Ajoute un filtre de date.");
    }

    private async Task PostAsync(string path, object payload)
    {
        using var response = await SendAsync(HttpMethod.Post, path, payload, "return=minimal");
        await EnsureSuccessAsync(response);
    }

    private async Task<T> PostAsync<T>(string path, object payload)
    {
        using var response = await SendAsync(HttpMethod.Post, path, payload);
        return await ReadAsync<T>(response);
    }

    private async Task<T> PostReturningAsync<T>(string path, object payload)
    {
        using var response = await SendAsync(HttpMethod.Post, path, payload, "return=representation");
        return await ReadAsync<List<T>>(response) is { Count: > 0 } rows
            ? rows[0]
            : throw new HttpRequestException("Supabase n’a pas renvoyé la ligne créée.");
    }

    private async Task PatchAsync(string path, object payload)
    {
        using var response = await SendAsync(HttpMethod.Patch, path, payload, "return=minimal");
        await EnsureSuccessAsync(response);
    }

    private async Task DeleteAsync(string path)
    {
        using var response = await SendAsync(HttpMethod.Delete, path, prefer: "return=minimal");
        await EnsureSuccessAsync(response);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? payload = null, string? prefer = null)
    {
        var request = CreateRequest(method, path);
        if (prefer is not null) request.Headers.TryAddWithoutValidation("Prefer", prefer);
        if (payload is not null) request.Content = JsonContent.Create(payload);
        return await Http.SendAsync(request);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, $"{ProjectUrl}/rest/v1/{path}");
        request.Headers.Add("apikey", PublishableKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(ReadError(body, (int)response.StatusCode));
        return JsonSerializer.Deserialize<T>(body, Json) ?? throw new HttpRequestException("Supabase a retourné une réponse vide.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(ReadError(body, (int)response.StatusCode));
    }

    private static string ReadError(string body, int status)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var detail = json.RootElement.TryGetProperty("message", out var msg) ? msg.GetString()
                : json.RootElement.TryGetProperty("details", out var details) ? details.GetString()
                : json.RootElement.TryGetProperty("hint", out var hint) ? hint.GetString() : null;
            if (!string.IsNullOrWhiteSpace(detail)) return detail;
        }
        catch (JsonException) { }
        return $"La requête Supabase a échoué (HTTP {status}).";
    }

    private static string FormatMoney(decimal amount) => $"{amount:N0} FCFA";

    public sealed record ClientRow(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("last_name")] string LastName,
        [property: JsonPropertyName("first_name")] string FirstName,
        [property: JsonPropertyName("phone_number")] string PhoneNumber,
        [property: JsonPropertyName("whatsapp_number")] string? WhatsAppNumber,
        [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt)
    { public string FullName => $"{FirstName} {LastName}"; }

    public sealed record TicketRow(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("ticket_number")] string TicketNumber,
        [property: JsonPropertyName("client_id")] Guid ClientId,
        [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
        [property: JsonPropertyName("is_express")] bool IsExpress);

    public sealed record ItemRow(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("ticket_id")] Guid TicketId,
        [property: JsonPropertyName("category")] string Category,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("unit_price")] decimal UnitPrice,
        [property: JsonPropertyName("deposited_at")] DateTimeOffset DepositedAt,
        [property: JsonPropertyName("expected_pickup_at")] DateTimeOffset ExpectedPickupAt,
        [property: JsonPropertyName("picked_up_at")] DateTimeOffset? PickedUpAt,
        [property: JsonPropertyName("status")] string Status);

    public sealed record TariffRow(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("price")] decimal Price,
        [property: JsonPropertyName("is_active")] bool IsActive,
        [property: JsonPropertyName("display_order")] int DisplayOrder)
    { public string DisplayPrice => $"{Price:N0}"; }

    public sealed record SettingsRow(
        [property: JsonPropertyName("express_surcharge")] decimal ExpressSurcharge,
        [property: JsonPropertyName("currency_code")] string CurrencyCode,
        [property: JsonPropertyName("business_name")] string BusinessName,
        [property: JsonPropertyName("business_address")] string BusinessAddress,
        [property: JsonPropertyName("business_phone")] string BusinessPhone,
        [property: JsonPropertyName("business_email")] string BusinessEmail,
        [property: JsonPropertyName("express_enabled")] bool ExpressEnabled,
        [property: JsonPropertyName("multiple_pickup_dates_enabled")] bool MultiplePickupDatesEnabled,
        [property: JsonPropertyName("show_tariff_on_home")] bool ShowTariffOnHome,
        [property: JsonPropertyName("debt_tracking_enabled")] bool DebtTrackingEnabled)
    {
        public static SettingsRow Default { get; } = new(1000m, "XAF", "L’Atelier du Lavage", "", "", "", true, true, true, true);
    }

    public sealed record HistoryRow([property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("ticket_id")] Guid TicketId,
        [property: JsonPropertyName("operation_type")] string OperationType,
        [property: JsonPropertyName("amount")] decimal? Amount,
        [property: JsonPropertyName("occurred_at")] DateTimeOffset OccurredAt,
        [property: JsonPropertyName("details")] JsonElement Details);

    private sealed record PaymentRow([property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("ticket_id")] Guid TicketId,
        [property: JsonPropertyName("amount")] decimal Amount,
        [property: JsonPropertyName("currency_code")] string CurrencyCode,
        [property: JsonPropertyName("paid_at")] DateTimeOffset PaidAt,
        [property: JsonPropertyName("method")] string Method);

    public sealed record ClientBalance([property: JsonPropertyName("total_amount")] decimal TotalAmount,
        [property: JsonPropertyName("paid_amount")] decimal PaidAmount,
        [property: JsonPropertyName("balance")] decimal Balance);

    private sealed record ReceiptData(
        [property: JsonPropertyName("ticketNumber")] string TicketNumber,
        [property: JsonPropertyName("clientName")] string ClientName,
        [property: JsonPropertyName("clientPhone")] string ClientPhone,
        [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
        [property: JsonPropertyName("isExpress")] bool IsExpress,
        [property: JsonPropertyName("totalAmount")] decimal TotalAmount,
        [property: JsonPropertyName("paidAmount")] decimal PaidAmount,
        [property: JsonPropertyName("balance")] decimal Balance,
        [property: JsonPropertyName("items")] List<ReceiptItemData> Items);

    private sealed record ReceiptItemData(
        [property: JsonPropertyName("category")] string Category,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("unitPrice")] decimal UnitPrice,
        [property: JsonPropertyName("depositedAt")] DateTimeOffset DepositedAt,
        [property: JsonPropertyName("expectedPickupAt")] DateTimeOffset ExpectedPickupAt,
        [property: JsonPropertyName("status")] string Status);

    public sealed record DebtRow([property: JsonPropertyName("clientId")] Guid ClientId,
        [property: JsonPropertyName("firstName")] string FirstName,
        [property: JsonPropertyName("lastName")] string LastName,
        [property: JsonPropertyName("amountDue")] decimal AmountDue,
        [property: JsonPropertyName("lastDebtAt")] DateTimeOffset? LastDebtAt)
    { public string FullName => $"{FirstName} {LastName}"; public string DisplayAmount => $"{AmountDue:N0} FCFA"; }

    public sealed record AdminDashboard([property: JsonPropertyName("clientCount")] int ClientCount,
        [property: JsonPropertyName("activeOrderCount")] int ActiveOrderCount,
        [property: JsonPropertyName("cashToday")] decimal CashToday,
        [property: JsonPropertyName("unpaidCount")] int UnpaidCount,
        [property: JsonPropertyName("debts")] List<DebtRow> Debts);

    public sealed record HistoryDisplay(string Date, string Client, string Operation, string Amount, string TicketNumber);
    public sealed record OperationHistoryEntry(DateTimeOffset OccurredAt, string OperationCode, string Operation,
        string Client, string TicketNumber, decimal? Amount, string Details)
    {
        public string DisplayDate => OccurredAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
        public string DisplayAmount => Amount is null ? "—" : $"{Amount.Value:N0} FCFA";
    }
    public sealed record PaymentHistoryEntry(DateTimeOffset PaidAt, string Client, string TicketNumber,
        decimal Amount, string MethodCode, string CurrencyCode)
    {
        public string DisplayDate => PaidAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
        public string DisplayAmount => $"{Amount:N0} {CurrencyCode.Trim()}";
        public string Method => MethodCode switch
        {
            "Cash" => "Espèces",
            "MobileMoney" => "Mobile Money",
            "BankTransfer" => "Virement",
            "Other" => "Autre",
            _ => MethodCode
        };
    }
    public sealed record NewTicketItem(string Category, string Description, decimal UnitPrice, DateTimeOffset ExpectedPickupAt, decimal ExpressSurcharge);
    public sealed record DashboardSnapshot(List<ClientRow> Clients, List<TicketRow> Tickets, List<ItemRow> Items,
        List<TariffRow> Tariffs, List<HistoryDisplay> History, Dictionary<string, int> StatusCounts,
        int ActiveTicketCount, decimal ExpressSurcharge, string CurrencyCode, SettingsRow Settings, AdminDashboard? Admin);
}
