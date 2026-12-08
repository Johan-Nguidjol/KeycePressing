using System.Text.Json;
using MySqlConnector;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Représente une action suggérée par l'assistant IA dans l'interface client.
/// </summary>
public sealed record AssistantActionDto(string Type, string Label, string? Url);

/// <summary>
/// Définit et exécute les outils métier appelables par l'assistant IA (clients, tickets, stats, e-mails).
/// </summary>
public sealed class AgentToolsExecutor(
    DatabaseConnectionFactory database,
    EmailNotificationService emailService)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static object[] GetToolDefinitions(bool isAdmin)
    {
        var tools = new List<object>
        {
            Tool("search_clients", "Recherche des clients par nom, prénom, téléphone, WhatsApp ou e-mail.",
                new
                {
                    type = "object",
                    properties = new { query = new { type = "string", description = "Nom, téléphone ou e-mail (vide pour les 15 derniers)." } }
                }),
            Tool("search_tickets", "Recherche des tickets par numéro TK-..., nom client, téléphone ou statut.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        query = new { type = "string", description = "Numéro TK-..., nom ou téléphone (optionnel)." },
                        status = new { type = "string", description = "Deposited, InProgress, Ready ou PickedUp (optionnel)." }
                    }
                }),
            Tool("get_ready_or_overdue_clients", "Liste les commandes prêtes à retirer, en retard ou impayées avec les coordonnées des clients.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        filter = new { type = "string", @enum = new[] { "ready", "overdue", "unpaid", "all" }, description = "Filtre cible." }
                    },
                    required = new[] { "filter" }
                }),
            Tool("list_pickup_requests", "Liste les commandes passées sur la page web et les demandes de ramassage à domicile.",
                new
                {
                    type = "object",
                    properties = new { status = new { type = "string", description = "Pending, Scheduled, PickedUpByCourier, ConvertedToTicket (optionnel)." } }
                }),
            Tool("send_ready_email", "Envoie réellement un e-mail de notification au client d'une commande prête via le serveur SMTP configuré.",
                new
                {
                    type = "object",
                    properties = new { ticketNumber = new { type = "string", description = "Numéro complet du ticket (ex. TK-20261205-...)." } },
                    required = new[] { "ticketNumber" }
                }),
            Tool("prepare_whatsapp_reminder", "Prépare un lien WhatsApp prêt à ouvrir (bouton cliquable) pour relancer un client sur un ticket ou par recherche nom/téléphone.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        ticketNumber = new { type = "string", description = "Numéro de ticket (ex. TK-...)." },
                        clientQuery = new { type = "string", description = "Nom ou téléphone du client si pas de ticketNumber." },
                        customMessage = new { type = "string", description = "Message personnalisé optionnel. Si vide, un message professionnel avec articles et solde est généré." }
                    }
                }),
            Tool("mark_ticket_ready", "Passe tous les articles non retirés d'un ticket au statut Prêt (Ready) et envoie l'alerte e-mail automatique si configurée.",
                new
                {
                    type = "object",
                    properties = new { ticketNumber = new { type = "string", description = "Numéro de ticket TK-..." } },
                    required = new[] { "ticketNumber" }
                }),
            Tool("create_client", "Crée une nouvelle fiche client dans la base de données.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        firstName = new { type = "string" },
                        lastName = new { type = "string" },
                        phoneNumber = new { type = "string" },
                        whatsappNumber = new { type = "string" },
                        email = new { type = "string" }
                    },
                    required = new[] { "firstName", "lastName", "phoneNumber" }
                }),
            Tool("schedule_pickup_request", "Planifie une commande Web (WEB-...) et assigne éventuellement un livreur.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        requestCode = new { type = "string", description = "Code WEB-..." },
                        courierName = new { type = "string", description = "Nom du livreur (optionnel)." }
                    },
                    required = new[] { "requestCode" }
                })
        };

        if (isAdmin)
        {
            tools.Add(Tool("get_finance_summary", "Récupère la caisse, les dépenses et le total des impayés pour une journée (Admin uniquement).",
                new
                {
                    type = "object",
                    properties = new { date = new { type = "string", description = "Date YYYY-MM-DD (optionnel, aujourd'hui par défaut)." } }
                }));
            tools.Add(Tool("record_expense", "Enregistre une dépense de caisse dans la base de données (Admin uniquement).",
                new
                {
                    type = "object",
                    properties = new
                    {
                        category = new { type = "string", description = "Ex. Produits, Électricité, Transport, Autre." },
                        description = new { type = "string" },
                        amount = new { type = "number" }
                    },
                    required = new[] { "category", "amount" }
                }));
        }

        return [.. tools];
    }

    public async Task<string> ExecuteAsync(
        string toolName,
        string argumentsJson,
        StaffSession user,
        List<AssistantActionDto> pendingActions,
        CancellationToken ct)
    {
        using var argsDoc = string.IsNullOrWhiteSpace(argumentsJson)
            ? JsonDocument.Parse("{}")
            : JsonDocument.Parse(argumentsJson);
        var args = argsDoc.RootElement;

        return toolName switch
        {
            "search_clients" => await SearchClientsAsync(Str(args, "query"), ct),
            "search_tickets" => await SearchTicketsAsync(Str(args, "query"), Str(args, "status"), ct),
            "get_ready_or_overdue_clients" => await GetReadyOrOverdueAsync(Str(args, "filter") ?? "all", ct),
            "list_pickup_requests" => await ListPickupRequestsAsync(Str(args, "status"), ct),
            "send_ready_email" => await SendReadyEmailAsync(Str(args, "ticketNumber"), ct),
            "prepare_whatsapp_reminder" => await PrepareWhatsAppAsync(Str(args, "ticketNumber"), Str(args, "clientQuery"), Str(args, "customMessage"), pendingActions, ct),
            "mark_ticket_ready" => await MarkTicketReadyAsync(Str(args, "ticketNumber"), user, ct),
            "create_client" => await CreateClientAsync(Str(args, "firstName"), Str(args, "lastName"), Str(args, "phoneNumber"), Str(args, "whatsappNumber"), Str(args, "email"), ct),
            "schedule_pickup_request" => await SchedulePickupAsync(Str(args, "requestCode"), Str(args, "courierName"), ct),
            "get_finance_summary" => user.IsAdmin
                ? await GetFinanceSummaryAsync(Str(args, "date"), ct)
                : Json(new { error = "Action réservée à l'administrateur." }),
            "record_expense" => user.IsAdmin
                ? await RecordExpenseAsync(Str(args, "category"), Str(args, "description"), Num(args, "amount"), user, ct)
                : Json(new { error = "Action réservée à l'administrateur." }),
            _ => Json(new { error = $"Outil inconnu : {toolName}" })
        };
    }

    private async Task<string> SearchClientsAsync(string? query, CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        const string sql = """
            SELECT c.id, CONCAT(c.first_name,' ',c.last_name), c.phone_number, c.whatsapp_number, c.email,
                   c.loyalty_points, c.credit_balance
            FROM clients c
            WHERE (@q IS NULL OR CONCAT(c.first_name,' ',c.last_name) LIKE CONCAT('%',@q,'%')
                   OR c.phone_number LIKE CONCAT('%',@q,'%') OR COALESCE(c.email,'') LIKE CONCAT('%',@q,'%'))
            ORDER BY c.created_at DESC
            LIMIT 15
            """;
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@q", string.IsNullOrWhiteSpace(query) ? DBNull.Value : query.Trim());
        var list = new List<object>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new
            {
                id = r.GetGuid(0),
                name = r.GetString(1),
                phone = r.GetString(2),
                whatsapp = r.IsDBNull(3) ? null : r.GetString(3),
                email = r.IsDBNull(4) ? null : r.GetString(4),
                loyaltyPoints = r.GetInt32(5),
                creditBalance = r.GetDecimal(6)
            });
        }
        return Json(new { count = list.Count, clients = list });
    }

    private async Task<string> SearchTicketsAsync(string? query, string? status, CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        const string sql = """
            SELECT t.ticket_number, CONCAT(c.first_name,' ',c.last_name), c.phone_number, c.email,
                   GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount) AS total,
                   COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)+t.credit_used AS paid,
                   GROUP_CONCAT(DISTINCT i.status ORDER BY i.status SEPARATOR ', ') AS statuses,
                   MIN(i.expected_pickup_at) AS pickup
            FROM tickets t
            JOIN clients c ON c.id=t.client_id
            LEFT JOIN ticket_items i ON i.ticket_id=t.id
            WHERE (@q IS NULL OR t.ticket_number LIKE CONCAT('%',@q,'%') OR CONCAT(c.first_name,' ',c.last_name) LIKE CONCAT('%',@q,'%') OR c.phone_number LIKE CONCAT('%',@q,'%'))
            GROUP BY t.id, t.ticket_number, c.first_name, c.last_name, c.phone_number, c.email, t.is_express, t.express_surcharge, t.discount_amount, t.credit_used, t.created_at
            ORDER BY t.created_at DESC
            LIMIT 20
            """;
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@q", string.IsNullOrWhiteSpace(query) ? DBNull.Value : query.Trim());
        var rows = new List<object>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var statuses = r.IsDBNull(6) ? "" : r.GetString(6);
            if (!string.IsNullOrWhiteSpace(status) && !statuses.Contains(status, StringComparison.OrdinalIgnoreCase))
                continue;
            var total = r.GetDecimal(4);
            var paid = r.GetDecimal(5);
            rows.Add(new
            {
                ticketNumber = r.GetString(0),
                client = r.GetString(1),
                phone = r.GetString(2),
                email = r.IsDBNull(3) ? null : r.GetString(3),
                total,
                paid,
                balance = Math.Max(0m, total - paid),
                statuses,
                expectedPickup = r.IsDBNull(7) ? (DateTime?)null : r.GetDateTime(7)
            });
        }
        return Json(new { count = rows.Count, tickets = rows });
    }

    private async Task<string> GetReadyOrOverdueAsync(string filter, CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        const string sql = """
            SELECT t.ticket_number, CONCAT(c.first_name,' ',c.last_name), c.phone_number, c.whatsapp_number, c.email,
                   GROUP_CONCAT(DISTINCT i.status SEPARATOR ',') AS statuses,
                   MIN(i.expected_pickup_at) AS pickup,
                   GREATEST(0, GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount)-t.credit_used-COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)) AS balance
            FROM tickets t
            JOIN clients c ON c.id=t.client_id
            JOIN ticket_items i ON i.ticket_id=t.id
            GROUP BY t.id, t.ticket_number, c.first_name, c.last_name, c.phone_number, c.whatsapp_number, c.email, t.is_express, t.express_surcharge, t.discount_amount, t.credit_used, t.created_at
            ORDER BY t.created_at DESC
            LIMIT 50
            """;
        await using var cmd = new MySqlCommand(sql, conn);
        var matches = new List<object>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var statuses = r.GetString(5);
            var pickup = r.GetDateTime(6);
            var balance = r.GetDecimal(7);
            var isAllReady = statuses.Split(',').All(s => s == "Ready");
            var isOverdue = !statuses.Split(',').All(s => s == "PickedUp") && pickup.Date < DateTime.Today;
            var isUnpaid = balance > 0;

            bool keep = filter switch
            {
                "ready" => isAllReady,
                "overdue" => isOverdue,
                "unpaid" => isUnpaid,
                _ => isAllReady || isOverdue || isUnpaid
            };
            if (!keep) continue;

            matches.Add(new
            {
                ticketNumber = r.GetString(0),
                client = r.GetString(1),
                phone = r.GetString(2),
                whatsapp = r.IsDBNull(3) ? null : r.GetString(3),
                email = r.IsDBNull(4) ? null : r.GetString(4),
                statuses,
                expectedPickup = pickup.ToString("yyyy-MM-dd"),
                balance,
                isReady = isAllReady,
                isOverdue
            });
        }
        return Json(new { filter, count = matches.Count, orders = matches.Take(20) });
    }

    private async Task<string> ListPickupRequestsAsync(string? status, CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        const string sql = """
            SELECT request_code, customer_name, phone_number, pickup_address, preferred_pickup_at, estimated_total, status, assigned_courier
            FROM pickup_requests
            WHERE (@status IS NULL OR status=@status)
            ORDER BY created_at DESC
            LIMIT 20
            """;
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@status", string.IsNullOrWhiteSpace(status) ? DBNull.Value : status.Trim());
        var rows = new List<object>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            rows.Add(new
            {
                requestCode = r.GetString(0),
                customerName = r.GetString(1),
                phone = r.GetString(2),
                address = r.GetString(3),
                preferredPickup = r.GetDateTime(4).ToString("yyyy-MM-dd HH:mm"),
                estimatedTotal = r.GetDecimal(5),
                status = r.GetString(6),
                courier = r.IsDBNull(7) ? null : r.GetString(7)
            });
        }
        return Json(new { count = rows.Count, requests = rows });
    }

    private async Task<string> SendReadyEmailAsync(string? ticketNumber, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ticketNumber))
            return Json(new { ok = false, message = "Numéro de ticket requis." });
        if (!emailService.IsConfigured)
            return Json(new { ok = false, message = "Service e-mail iCloud non configuré dans Paramètres > Envoi direct des e-mails." });

        await using var conn = await database.OpenAsync(ct);
        await using var find = new MySqlCommand("""
            SELECT t.id, t.ticket_number, CONCAT(c.first_name,' ',c.last_name), c.email, s.business_name, s.currency_code
            FROM tickets t
            JOIN clients c ON c.id=t.client_id
            JOIN pressing_settings s ON s.id=1
            WHERE t.ticket_number=@num
            """, conn);
        find.Parameters.AddWithValue("@num", ticketNumber.Trim());

        Guid ticketId;
        string number, clientName, businessName, currency;
        string? email;
        await using (var r = await find.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct))
                return Json(new { ok = false, message = $"Ticket {ticketNumber} introuvable." });
            ticketId = r.GetGuid(0);
            number = r.GetString(1);
            clientName = r.GetString(2);
            email = r.IsDBNull(3) ? null : r.GetString(3);
            businessName = r.GetString(4);
            currency = r.GetString(5);
        }

        if (string.IsNullOrWhiteSpace(email))
            return Json(new { ok = false, message = $"Le client {clientName} n'a pas d'adresse e-mail enregistrée." });

        var articles = new List<string>();
        await using (var aCmd = new MySqlCommand("SELECT category,SUM(quantity) FROM ticket_items WHERE ticket_id=@id GROUP BY category", conn))
        {
            aCmd.Parameters.AddWithValue("@id", ticketId.ToString());
            await using var r = await aCmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) articles.Add($"{r.GetInt32(1)} {r.GetString(0)}");
        }

        decimal balance;
        await using (var bCmd = new MySqlCommand("""
            SELECT GREATEST(0, GREATEST(0, COALESCE((SELECT SUM(i.quantity*i.unit_price) FROM ticket_items i WHERE i.ticket_id=t.id),0)
                   + CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END - t.discount_amount)
                   - t.credit_used
                   - COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0))
            FROM tickets t WHERE t.id=@id
            """, conn))
        {
            bCmd.Parameters.AddWithValue("@id", ticketId.ToString());
            balance = Convert.ToDecimal(await bCmd.ExecuteScalarAsync(ct));
        }

        try
        {
            await emailService.SendReadyNoticeAsync(email, clientName, number, string.Join(", ", articles), businessName, balance, currency, ct);
            return Json(new { ok = true, message = $"E-mail envoyé à {email} pour {clientName} ({number}).", to = email, balance });
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, message = $"Échec d'envoi e-mail : {ex.Message}" });
        }
    }

    private async Task<string> PrepareWhatsAppAsync(
        string? ticketNumber,
        string? clientQuery,
        string? customMessage,
        List<AssistantActionDto> pendingActions,
        CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);

        string clientName = "", rawPhone = "", currency = "FCFA";
        string? resolvedTicket = null;
        decimal balance = 0m;
        var articles = new List<string>();

        if (!string.IsNullOrWhiteSpace(ticketNumber))
        {
            await using var cmd = new MySqlCommand("""
                SELECT t.id, t.ticket_number, CONCAT(c.first_name,' ',c.last_name), COALESCE(NULLIF(c.whatsapp_number,''), c.phone_number),
                       s.currency_code,
                       GREATEST(0, GREATEST(0, COALESCE((SELECT SUM(i.quantity*i.unit_price) FROM ticket_items i WHERE i.ticket_id=t.id),0)
                       + CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END - t.discount_amount)
                       - t.credit_used
                       - COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0))
                FROM tickets t
                JOIN clients c ON c.id=t.client_id
                JOIN pressing_settings s ON s.id=1
                WHERE t.ticket_number=@num
                """, conn);
            cmd.Parameters.AddWithValue("@num", ticketNumber.Trim());
            Guid tid = Guid.Empty;
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await r.ReadAsync(ct))
                    return Json(new { ok = false, message = $"Ticket {ticketNumber} introuvable." });
                tid = r.GetGuid(0);
                resolvedTicket = r.GetString(1);
                clientName = r.GetString(2);
                rawPhone = r.GetString(3);
                currency = r.GetString(4);
                balance = r.GetDecimal(5);
            }

            await using var aCmd = new MySqlCommand("SELECT category,SUM(quantity) FROM ticket_items WHERE ticket_id=@id GROUP BY category", conn);
            aCmd.Parameters.AddWithValue("@id", tid.ToString());
            await using var ar = await aCmd.ExecuteReaderAsync(ct);
            while (await ar.ReadAsync(ct)) articles.Add($"{ar.GetInt32(1)} {ar.GetString(0)}");
        }
        else if (!string.IsNullOrWhiteSpace(clientQuery))
        {
            await using var cmd = new MySqlCommand("""
                SELECT CONCAT(first_name,' ',last_name), COALESCE(NULLIF(whatsapp_number,''), phone_number)
                FROM clients
                WHERE CONCAT(first_name,' ',last_name) LIKE CONCAT('%',@q,'%') OR phone_number LIKE CONCAT('%',@q,'%')
                ORDER BY created_at DESC LIMIT 1
                """, conn);
            cmd.Parameters.AddWithValue("@q", clientQuery.Trim());
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct))
                return Json(new { ok = false, message = $"Client '{clientQuery}' introuvable." });
            clientName = r.GetString(0);
            rawPhone = r.GetString(1);
        }
        else
        {
            return Json(new { ok = false, message = "Indique un numéro de ticket ou le nom/téléphone du client." });
        }

        var digits = new string(rawPhone.Where(char.IsDigit).ToArray());
        if (digits.Length is < 8 or > 15)
            return Json(new { ok = false, message = $"Numéro WhatsApp invalide pour {clientName} ({rawPhone})." });

        var message = !string.IsNullOrWhiteSpace(customMessage)
            ? customMessage.Trim()
            : resolvedTicket is not null
                ? $"Bonjour {clientName}, votre commande {resolvedTicket}" +
                  (articles.Count > 0 ? $" ({string.Join(", ", articles)})" : "") +
                  " est prête ! " +
                  (balance > 0 ? $"Solde à régler au retrait : {balance:N0} {currency}." : "Votre commande est déjà réglée.") +
                  " Vous pouvez passer la retirer au pressing. Merci."
                : $"Bonjour {clientName}, message de Keyce Pressing concernant vos commandes. N'hésitez pas à passer au pressing.";

        var url = $"https://wa.me/{digits}?text={Uri.EscapeDataString(message)}";
        pendingActions.Add(new AssistantActionDto("open_whatsapp", $"💬 Ouvrir WhatsApp — {clientName}", url));

        return Json(new { ok = true, client = clientName, phone = digits, whatsappUrl = url, message });
    }

    private async Task<string> MarkTicketReadyAsync(string? ticketNumber, StaffSession user, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ticketNumber))
            return Json(new { ok = false, message = "Numéro de ticket requis." });

        await using var conn = await database.OpenAsync(ct);
        await using var find = new MySqlCommand("SELECT id FROM tickets WHERE ticket_number=@num", conn);
        find.Parameters.AddWithValue("@num", ticketNumber.Trim());
        var val = await find.ExecuteScalarAsync(ct);
        if (val is null)
            return Json(new { ok = false, message = $"Ticket {ticketNumber} introuvable." });

        var ticketId = Guid.Parse(Convert.ToString(val)!);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var toUpdate = new List<(Guid ItemId, string OldStatus)>();
        await using (var listCmd = new MySqlCommand("SELECT id,status FROM ticket_items WHERE ticket_id=@t AND status IN ('Deposited','InProgress') FOR UPDATE", conn, tx))
        {
            listCmd.Parameters.AddWithValue("@t", ticketId.ToString());
            await using var r = await listCmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) toUpdate.Add((r.GetGuid(0), r.GetString(1)));
        }

        if (toUpdate.Count > 0)
        {
            await using var upd = new MySqlCommand("UPDATE ticket_items SET status='Ready' WHERE ticket_id=@t AND status IN ('Deposited','InProgress')", conn, tx);
            upd.Parameters.AddWithValue("@t", ticketId.ToString());
            await upd.ExecuteNonQueryAsync(ct);

            foreach (var (itemId, oldStatus) in toUpdate)
            {
                await using var h = new MySqlCommand("INSERT INTO operation_history(ticket_id,item_id,user_id,operation_type,details) VALUES(@t,@i,@u,'StatusChanged',JSON_OBJECT('from',@f,'to','Ready','source','agent'))", conn, tx);
                h.Parameters.AddWithValue("@t", ticketId.ToString());
                h.Parameters.AddWithValue("@i", itemId.ToString());
                h.Parameters.AddWithValue("@u", user.Id.ToString());
                h.Parameters.AddWithValue("@f", oldStatus);
                await h.ExecuteNonQueryAsync(ct);
            }
        }
        await tx.CommitAsync(ct);

        var notify = await PickupOrderEndpoints.TryAutoNotifyReadyAsync(ticketId, conn, emailService, ct);
        return Json(new
        {
            ok = true,
            ticketNumber,
            updatedItems = toUpdate.Count,
            autoEmailSent = notify.AutoEmailSent,
            autoEmailInfo = notify.AutoEmailInfo
        });
    }

    private async Task<string> CreateClientAsync(string? firstName, string? lastName, string? phone, string? whatsapp, string? email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) || string.IsNullOrWhiteSpace(phone))
            return Json(new { ok = false, message = "Prénom, nom et téléphone obligatoires." });

        await using var conn = await database.OpenAsync(ct);
        var id = Guid.NewGuid();
        await using var cmd = new MySqlCommand(
            "INSERT INTO clients(id,last_name,first_name,phone_number,whatsapp_number,email) VALUES(@id,@last,@first,@phone,@wa,@email)",
            conn);
        cmd.Parameters.AddWithValue("@id", id.ToString());
        cmd.Parameters.AddWithValue("@last", lastName.Trim());
        cmd.Parameters.AddWithValue("@first", firstName.Trim());
        cmd.Parameters.AddWithValue("@phone", phone.Trim());
        cmd.Parameters.AddWithValue("@wa", string.IsNullOrWhiteSpace(whatsapp) ? DBNull.Value : whatsapp.Trim());
        cmd.Parameters.AddWithValue("@email", string.IsNullOrWhiteSpace(email) ? DBNull.Value : email.Trim());
        await cmd.ExecuteNonQueryAsync(ct);

        return Json(new { ok = true, clientId = id, fullName = $"{firstName.Trim()} {lastName.Trim()}", phone = phone.Trim() });
    }

    private async Task<string> SchedulePickupAsync(string? requestCode, string? courierName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(requestCode))
            return Json(new { ok = false, message = "Code WEB-... requis." });

        await using var conn = await database.OpenAsync(ct);
        await using var cmd = new MySqlCommand(
            "UPDATE pickup_requests SET status='Scheduled', assigned_courier=COALESCE(@courier, assigned_courier) WHERE request_code=@code AND status IN ('Pending','Scheduled')",
            conn);
        cmd.Parameters.AddWithValue("@code", requestCode.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("@courier", string.IsNullOrWhiteSpace(courierName) ? DBNull.Value : courierName.Trim());
        var updated = await cmd.ExecuteNonQueryAsync(ct);

        return updated == 0
            ? Json(new { ok = false, message = $"Demande {requestCode} introuvable ou déjà traitée." })
            : Json(new { ok = true, requestCode, status = "Scheduled", courier = courierName });
    }

    private async Task<string> GetFinanceSummaryAsync(string? dateText, CancellationToken ct)
    {
        var day = DateTime.TryParse(dateText, out var parsed) ? parsed.Date : DateTime.Today;
        await using var conn = await database.OpenAsync(ct);

        await using var pCmd = new MySqlCommand("SELECT COALESCE(SUM(amount),0) FROM payments WHERE paid_at>=@d AND paid_at<DATE_ADD(@d,INTERVAL 1 DAY)", conn);
        pCmd.Parameters.AddWithValue("@d", day);
        var collected = Convert.ToDecimal(await pCmd.ExecuteScalarAsync(ct));

        await using var eCmd = new MySqlCommand("SELECT COALESCE(SUM(amount),0) FROM cash_expenses WHERE spent_at>=@d AND spent_at<DATE_ADD(@d,INTERVAL 1 DAY)", conn);
        eCmd.Parameters.AddWithValue("@d", day);
        var expenses = Convert.ToDecimal(await eCmd.ExecuteScalarAsync(ct));

        return Json(new
        {
            date = day.ToString("yyyy-MM-dd"),
            collected,
            expenses,
            theoreticalCash = collected - expenses
        });
    }

    private async Task<string> RecordExpenseAsync(string? category, string? description, decimal amount, StaffSession user, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(category) || amount <= 0)
            return Json(new { ok = false, message = "Catégorie et montant positif requis." });

        await using var conn = await database.OpenAsync(ct);
        var id = Guid.NewGuid();
        await using var cmd = new MySqlCommand(
            "INSERT INTO cash_expenses(id,category,description,amount,created_by) VALUES(@id,@cat,@desc,@amt,@user)",
            conn);
        cmd.Parameters.AddWithValue("@id", id.ToString());
        cmd.Parameters.AddWithValue("@cat", category.Trim());
        cmd.Parameters.AddWithValue("@desc", description?.Trim() ?? "");
        cmd.Parameters.AddWithValue("@amt", amount);
        cmd.Parameters.AddWithValue("@user", user.Id.ToString());
        await cmd.ExecuteNonQueryAsync(ct);

        return Json(new { ok = true, expenseId = id, category = category.Trim(), amount });
    }

    private static object Tool(string name, string description, object parameters) => new
    {
        type = "function",
        function = new { name, description, parameters }
    };

    private static string? Str(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static decimal Num(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.TryGetDecimal(out var val) ? val : 0m;

    private static string Json(object obj) => JsonSerializer.Serialize(obj, JsonOptions);
}
