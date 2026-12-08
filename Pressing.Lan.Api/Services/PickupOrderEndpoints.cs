using System.Text.Json;
using MySqlConnector;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Endpoints publics et internes pour les demandes de ramassage à domicile et le catalogue web.
/// </summary>
public static class PickupOrderEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapPickupAndWebEndpoints(this WebApplication app)
    {
        app.MapGet("/api/public/catalog", async (DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            await using var connection = await database.OpenAsync(ct);

            string businessName = "Keyce Pressing", businessAddress = "", businessPhone = "", currency = "FCFA";
            decimal expressSurcharge = 1000m;
            bool expressEnabled = true;

            await using (var cmd = new MySqlCommand(
                "SELECT business_name,business_address,business_phone,currency_code,express_surcharge,express_enabled FROM pressing_settings WHERE id=1",
                connection))
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                if (await reader.ReadAsync(ct))
                {
                    businessName = reader.GetString(0);
                    businessAddress = reader.GetString(1);
                    businessPhone = reader.GetString(2);
                    currency = reader.GetString(3);
                    expressSurcharge = reader.GetDecimal(4);
                    expressEnabled = reader.GetBoolean(5);
                }
            }

            var tariffs = new List<PublicTariffDto>();
            await using (var cmd = new MySqlCommand(
                "SELECT id,name,price FROM pricing_categories WHERE is_active=1 ORDER BY display_order,name",
                connection))
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    tariffs.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetDecimal(2)));
                }
            }

            return Results.Ok(new PublicCatalogDto(
                businessName,
                businessAddress,
                businessPhone,
                currency,
                expressSurcharge,
                expressEnabled,
                AllowedTreatments(),
                tariffs));
        });

        app.MapPost("/api/public/pickup-requests", async (PublicPickupInput input, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(input.CustomerName) || input.CustomerName.Trim().Length < 2)
                return Results.BadRequest(new { message = "Saisis ton nom complet." });
            if (string.IsNullOrWhiteSpace(input.PhoneNumber) || NormalizePhone(input.PhoneNumber).Length < 8)
                return Results.BadRequest(new { message = "Saisis un numéro de téléphone valide (8 chiffres minimum)." });
            if (string.IsNullOrWhiteSpace(input.PickupAddress) || input.PickupAddress.Trim().Length < 5)
                return Results.BadRequest(new { message = "Précise l'adresse complète de ramassage." });
            if (!string.IsNullOrWhiteSpace(input.Email) && !(input.Email.Contains('@') && input.Email.Contains('.', StringComparison.Ordinal)))
                return Results.BadRequest(new { message = "L'adresse e-mail saisie semble invalide." });
            if (input.Items is null || input.Items.Count is < 1 or > 25)
                return Results.BadRequest(new { message = "Ajoute entre 1 et 25 lignes d'articles." });

            var preferredPickup = input.PreferredPickupAt == default
                ? DateTime.Now.AddHours(2)
                : input.PreferredPickupAt;

            await using var connection = await database.OpenAsync(ct);

            var tariffPrices = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            await using (var cmd = new MySqlCommand("SELECT name,price FROM pricing_categories WHERE is_active=1", connection))
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    tariffPrices[reader.GetString(0)] = reader.GetDecimal(1);
                }
            }

            decimal expressSurcharge = 1000m;
            bool expressEnabled = true;
            await using (var cmd = new MySqlCommand("SELECT express_surcharge,express_enabled FROM pressing_settings WHERE id=1", connection))
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                if (await reader.ReadAsync(ct))
                {
                    expressSurcharge = reader.GetDecimal(0);
                    expressEnabled = reader.GetBoolean(1);
                }
            }

            var normalizedItems = new List<PickupRequestItemDto>();
            foreach (var raw in input.Items)
            {
                var category = raw.Category?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(category) || !tariffPrices.TryGetValue(category, out var unitPrice))
                    return Results.BadRequest(new { message = $"Catégorie inconnue ou inactive : {category}" });
                if (raw.Quantity is < 1 or > 100)
                    return Results.BadRequest(new { message = "La quantité par ligne doit être comprise entre 1 et 100." });

                var treatments = NormalizeTreatments(raw.Treatments);
                if (treatments.Count == 0) treatments = ["Lavage", "Repassage"];

                normalizedItems.Add(new PickupRequestItemDto(
                    category,
                    (raw.Description ?? "").Trim(),
                    raw.Quantity,
                    unitPrice,
                    treatments));
            }

            var isExpress = input.IsExpress && expressEnabled;
            var estimatedTotal = normalizedItems.Sum(x => x.UnitPrice * x.Quantity) + (isExpress ? expressSurcharge : 0m);

            var id = Guid.NewGuid();
            var requestCode = "WEB-" + DateTime.Now.ToString("yyyyMMdd") + "-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

            await using var insert = new MySqlCommand("""
                INSERT INTO pickup_requests(
                    id, request_code, customer_name, phone_number, whatsapp_number, email,
                    pickup_address, preferred_pickup_at, is_express, items_json, estimated_total, notes, status)
                VALUES(
                    @id, @code, @name, @phone, @whatsapp, @email,
                    @address, @pickupAt, @express, @itemsJson, @total, @notes, 'Pending')
                """, connection);

            insert.Parameters.AddWithValue("@id", id.ToString());
            insert.Parameters.AddWithValue("@code", requestCode);
            insert.Parameters.AddWithValue("@name", input.CustomerName.Trim());
            insert.Parameters.AddWithValue("@phone", input.PhoneNumber.Trim());
            insert.Parameters.AddWithValue("@whatsapp", string.IsNullOrWhiteSpace(input.WhatsAppNumber) ? DBNull.Value : input.WhatsAppNumber.Trim());
            insert.Parameters.AddWithValue("@email", string.IsNullOrWhiteSpace(input.Email) ? DBNull.Value : input.Email.Trim());
            insert.Parameters.AddWithValue("@address", input.PickupAddress.Trim());
            insert.Parameters.AddWithValue("@pickupAt", preferredPickup);
            insert.Parameters.AddWithValue("@express", isExpress);
            insert.Parameters.AddWithValue("@itemsJson", JsonSerializer.Serialize(normalizedItems, JsonOptions));
            insert.Parameters.AddWithValue("@total", estimatedTotal);
            insert.Parameters.AddWithValue("@notes", input.Notes?.Trim() ?? "");

            await insert.ExecuteNonQueryAsync(ct);

            return Results.Created($"/api/public/track?code={requestCode}", new
            {
                id,
                requestCode,
                estimatedTotal,
                status = "Pending",
                message = "Votre demande de ramassage a bien été enregistrée."
            });
        });

        app.MapGet("/api/public/track", async (string? code, string? phone, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(phone))
                return Results.BadRequest(new { message = "Renseigne ton code de suivi (WEB-... ou TK-...) et ton numéro de téléphone." });

            var cleanCode = code.Trim().ToUpperInvariant();
            var phoneDigits = NormalizePhone(phone);
            if (phoneDigits.Length < 4)
                return Results.BadRequest(new { message = "Saisis au moins les 4 derniers chiffres de ton numéro de téléphone." });

            await using var connection = await database.OpenAsync(ct);

            string businessName = "Keyce Pressing", businessAddress = "", businessPhone = "", currency = "FCFA";
            await using (var settingsCmd = new MySqlCommand("SELECT business_name,business_address,business_phone,currency_code FROM pressing_settings WHERE id=1", connection))
            await using (var sReader = await settingsCmd.ExecuteReaderAsync(ct))
            {
                if (await sReader.ReadAsync(ct))
                {
                    businessName = sReader.GetString(0);
                    businessAddress = sReader.GetString(1);
                    businessPhone = sReader.GetString(2);
                    currency = sReader.GetString(3);
                }
            }

            // 1. Recherche d'une demande Web (WEB-...)
            Guid? linkedTicketId = null;
            PublicTrackingDto? pickupTrack = null;

            await using (var pickupCmd = new MySqlCommand("""
                SELECT id, request_code, customer_name, phone_number, pickup_address, preferred_pickup_at,
                       is_express, items_json, estimated_total, notes, status, assigned_courier, ticket_id, created_at
                FROM pickup_requests
                WHERE request_code=@code
                """, connection))
            {
                pickupCmd.Parameters.AddWithValue("@code", cleanCode);
                await using var reader = await pickupCmd.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct))
                {
                    var storedPhone = NormalizePhone(reader.GetString(3));
                    if (!PhoneMatches(storedPhone, phoneDigits))
                        return Results.NotFound(new { message = "Aucune commande trouvée avec ce code et ce numéro de téléphone." });

                    var pickupStatus = reader.GetString(10);
                    linkedTicketId = reader.IsDBNull(12) ? null : reader.GetGuid(12);
                    var items = DeserializeItems(reader.GetString(7));

                    pickupTrack = new PublicTrackingDto(
                        SourceType: "pickup",
                        TrackingCode: reader.GetString(1),
                        TicketNumber: null,
                        CustomerName: reader.GetString(2),
                        PickupAddress: reader.GetString(4),
                        PreferredPickupAt: reader.GetDateTime(5),
                        AssignedCourier: reader.IsDBNull(11) ? null : reader.GetString(11),
                        OverallStage: MapPickupStage(pickupStatus),
                        OverallLabel: MapPickupLabel(pickupStatus),
                        IsReadyForPickup: false,
                        IsExpress: reader.GetBoolean(6),
                        TotalAmount: reader.GetDecimal(8),
                        PaidAmount: 0m,
                        BalanceAmount: reader.GetDecimal(8),
                        CurrencyCode: currency,
                        BusinessName: businessName,
                        BusinessAddress: businessAddress,
                        BusinessPhone: businessPhone,
                        CreatedAt: reader.GetDateTime(13),
                        Items: items.Select(x => new PublicTrackedItemDto(
                            x.Category, x.Description, x.Quantity, x.UnitPrice, null,
                            MapPickupLabel(pickupStatus), pickupStatus, x.Treatments)).ToList());
                }
            }

            // 2. Si code TK-... direct ou demande Web déjà convertie en ticket officiel
            if (linkedTicketId.HasValue || cleanCode.StartsWith("TK-", StringComparison.Ordinal))
            {
                var ticketSql = linkedTicketId.HasValue
                    ? """
                      SELECT t.id, t.ticket_number, t.created_at, t.is_express, t.express_surcharge,
                             t.discount_amount, t.credit_used,
                             CONCAT(c.first_name,' ',c.last_name), c.phone_number
                      FROM tickets t JOIN clients c ON c.id=t.client_id
                      WHERE t.id=@ticketId
                      """
                    : """
                      SELECT t.id, t.ticket_number, t.created_at, t.is_express, t.express_surcharge,
                             t.discount_amount, t.credit_used,
                             CONCAT(c.first_name,' ',c.last_name), c.phone_number
                      FROM tickets t JOIN clients c ON c.id=t.client_id
                      WHERE t.ticket_number=@code
                      """;

                Guid ticketId = Guid.Empty;
                string ticketNumber = "", clientName = "", clientPhone = "";
                DateTime ticketCreatedAt = DateTime.Now;
                bool isExpress = false;
                decimal surcharge = 0m, discountAmount = 0m, creditUsed = 0m;
                bool foundTicket = false;

                await using (var tCmd = new MySqlCommand(ticketSql, connection))
                {
                    if (linkedTicketId.HasValue) tCmd.Parameters.AddWithValue("@ticketId", linkedTicketId.Value.ToString());
                    else tCmd.Parameters.AddWithValue("@code", cleanCode);

                    await using var reader = await tCmd.ExecuteReaderAsync(ct);
                    if (await reader.ReadAsync(ct))
                    {
                        foundTicket = true;
                        ticketId = reader.GetGuid(0);
                        ticketNumber = reader.GetString(1);
                        ticketCreatedAt = reader.GetDateTime(2);
                        isExpress = reader.GetBoolean(3);
                        surcharge = reader.GetDecimal(4);
                        discountAmount = reader.GetDecimal(5);
                        creditUsed = reader.GetDecimal(6);
                        clientName = reader.GetString(7);
                        clientPhone = reader.GetString(8);
                    }
                }

                if (foundTicket)
                {
                    if (!linkedTicketId.HasValue && !PhoneMatches(NormalizePhone(clientPhone), phoneDigits))
                        return Results.NotFound(new { message = "Aucune commande trouvée avec ce code et ce numéro de téléphone." });

                    var trackedItems = new List<PublicTrackedItemDto>();
                    await using (var iCmd = new MySqlCommand(
                        "SELECT category,description,quantity,unit_price,expected_pickup_at,status,treatments FROM ticket_items WHERE ticket_id=@id ORDER BY deposited_at",
                        connection))
                    {
                        iCmd.Parameters.AddWithValue("@id", ticketId.ToString());
                        await using var reader = await iCmd.ExecuteReaderAsync(ct);
                        while (await reader.ReadAsync(ct))
                        {
                            var st = reader.GetString(5);
                            trackedItems.Add(new(
                                reader.GetString(0),
                                reader.GetString(1),
                                reader.GetInt32(2),
                                reader.GetDecimal(3),
                                reader.GetDateTime(4),
                                MapItemStatusLabel(st),
                                st,
                                ParseTreatments(reader.GetString(6))));
                        }
                    }

                    decimal paid = 0m;
                    await using (var pCmd = new MySqlCommand("SELECT COALESCE(SUM(amount),0) FROM payments WHERE ticket_id=@id", connection))
                    {
                        pCmd.Parameters.AddWithValue("@id", ticketId.ToString());
                        paid = Convert.ToDecimal(await pCmd.ExecuteScalarAsync(ct));
                    }

                    var grossTotal = trackedItems.Sum(x => x.UnitPrice * x.Quantity) + (isExpress ? surcharge : 0m);
                    var total = Math.Max(0m, grossTotal - discountAmount);
                    var effectivePaid = paid + creditUsed;
                    var (stage, label, readyForPickup) = ComputeTicketStage(trackedItems);

                    return Results.Ok(new PublicTrackingDto(
                        SourceType: pickupTrack is not null ? "pickup+ticket" : "ticket",
                        TrackingCode: pickupTrack?.TrackingCode ?? ticketNumber,
                        TicketNumber: ticketNumber,
                        CustomerName: clientName,
                        PickupAddress: pickupTrack?.PickupAddress,
                        PreferredPickupAt: pickupTrack?.PreferredPickupAt,
                        AssignedCourier: pickupTrack?.AssignedCourier,
                        OverallStage: stage,
                        OverallLabel: label,
                        IsReadyForPickup: readyForPickup,
                        IsExpress: isExpress,
                        TotalAmount: total,
                        PaidAmount: effectivePaid,
                        BalanceAmount: Math.Max(0m, total - effectivePaid),
                        CurrencyCode: currency,
                        BusinessName: businessName,
                        BusinessAddress: businessAddress,
                        BusinessPhone: businessPhone,
                        CreatedAt: ticketCreatedAt,
                        Items: trackedItems));
                }
            }

            if (pickupTrack is not null)
                return Results.Ok(pickupTrack);

            return Results.NotFound(new { message = "Aucune commande trouvée avec ce code et ce numéro de téléphone." });
        });

        app.MapGet("/api/pickup-requests", async (string? status, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            if (sessions.GetSession(context) is null) return Results.Unauthorized();
            await using var connection = await database.OpenAsync(ct);
            const string sql = """
                SELECT p.id, p.request_code, p.customer_name, p.phone_number, p.whatsapp_number, p.email,
                       p.pickup_address, p.preferred_pickup_at, p.is_express, p.items_json, p.estimated_total,
                       p.notes, p.status, p.assigned_courier, p.client_id, p.ticket_id, t.ticket_number, p.created_at
                FROM pickup_requests p
                LEFT JOIN tickets t ON t.id = p.ticket_id
                WHERE (@status IS NULL OR p.status = @status)
                ORDER BY CASE p.status
                    WHEN 'Pending' THEN 0
                    WHEN 'Scheduled' THEN 1
                    WHEN 'PickedUpByCourier' THEN 2
                    WHEN 'ConvertedToTicket' THEN 3
                    ELSE 4 END, p.preferred_pickup_at ASC, p.created_at DESC
                LIMIT 500
                """;
            await using var cmd = new MySqlCommand(sql, connection);
            cmd.Parameters.AddWithValue("@status", string.IsNullOrWhiteSpace(status) ? DBNull.Value : status.Trim());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            var rows = new List<PickupRequestAdminDto>();
            while (await reader.ReadAsync(ct))
            {
                rows.Add(new PickupRequestAdminDto(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.GetString(6),
                    reader.GetDateTime(7),
                    reader.GetBoolean(8),
                    DeserializeItems(reader.GetString(9)),
                    reader.GetDecimal(10),
                    reader.GetString(11),
                    reader.GetString(12),
                    reader.IsDBNull(13) ? null : reader.GetString(13),
                    reader.IsDBNull(14) ? null : reader.GetGuid(14),
                    reader.IsDBNull(15) ? null : reader.GetGuid(15),
                    reader.IsDBNull(16) ? null : reader.GetString(16),
                    reader.GetDateTime(17)));
            }
            return Results.Ok(rows);
        });

        app.MapPut("/api/pickup-requests/{id:guid}/status", async (Guid id, UpdatePickupStatusInput input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            if (sessions.GetSession(context) is null) return Results.Unauthorized();
            var allowed = new[] { "Pending", "Scheduled", "PickedUpByCourier", "Cancelled" };
            if (!allowed.Contains(input.Status))
                return Results.BadRequest(new { message = "Statut de ramassage invalide." });

            await using var connection = await database.OpenAsync(ct);
            await using var cmd = new MySqlCommand("""
                UPDATE pickup_requests
                SET status=@status,
                    assigned_courier=COALESCE(@courier, assigned_courier)
                WHERE id=@id AND status <> 'ConvertedToTicket'
                """, connection);
            cmd.Parameters.AddWithValue("@status", input.Status);
            cmd.Parameters.AddWithValue("@courier", string.IsNullOrWhiteSpace(input.AssignedCourier) ? DBNull.Value : input.AssignedCourier.Trim());
            cmd.Parameters.AddWithValue("@id", id.ToString());

            var updated = await cmd.ExecuteNonQueryAsync(ct);
            return updated == 0
                ? Results.Conflict(new { message = "Demande introuvable ou déjà convertie en ticket." })
                : Results.NoContent();
        });

        app.MapPost("/api/pickup-requests/{id:guid}/convert-to-ticket", async (Guid id, ConvertPickupInput? input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();

            await using var connection = await database.OpenAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            try
            {
                await using var load = new MySqlCommand("""
                    SELECT request_code, customer_name, phone_number, whatsapp_number, email,
                           pickup_address, is_express, items_json, notes, status
                    FROM pickup_requests WHERE id=@id FOR UPDATE
                    """, connection, transaction);
                load.Parameters.AddWithValue("@id", id.ToString());

                string requestCode, customerName, phone, pickupAddress, itemsJson, notes, status;
                string? whatsapp, email;
                bool isExpress;
                await using (var reader = await load.ExecuteReaderAsync(ct))
                {
                    if (!await reader.ReadAsync(ct)) { await transaction.RollbackAsync(ct); return Results.NotFound(); }
                    requestCode = reader.GetString(0);
                    customerName = reader.GetString(1);
                    phone = reader.GetString(2);
                    whatsapp = reader.IsDBNull(3) ? null : reader.GetString(3);
                    email = reader.IsDBNull(4) ? null : reader.GetString(4);
                    pickupAddress = reader.GetString(5);
                    isExpress = reader.GetBoolean(6);
                    itemsJson = reader.GetString(7);
                    notes = reader.GetString(8);
                    status = reader.GetString(9);
                }

                if (status is "ConvertedToTicket" or "Cancelled")
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new { message = "Cette demande a déjà été convertie ou annulée." });
                }

                var items = DeserializeItems(itemsJson);
                if (items.Count == 0)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.BadRequest(new { message = "La demande ne contient aucun article." });
                }

                decimal expressSurcharge = 1000m;
                await using (var sCmd = new MySqlCommand("SELECT express_surcharge FROM pressing_settings WHERE id=1", connection, transaction))
                {
                    var val = await sCmd.ExecuteScalarAsync(ct);
                    if (val is not null and not DBNull) expressSurcharge = Convert.ToDecimal(val);
                }

                // Trouve ou crée le client via le numéro de téléphone
                Guid clientId = Guid.Empty;
                var phoneDigits = NormalizePhone(phone);
                await using (var findClient = new MySqlCommand(
                    "SELECT id,phone_number FROM clients ORDER BY created_at DESC LIMIT 2000",
                    connection, transaction))
                await using (var cReader = await findClient.ExecuteReaderAsync(ct))
                {
                    while (await cReader.ReadAsync(ct))
                    {
                        if (PhoneMatches(NormalizePhone(cReader.GetString(1)), phoneDigits))
                        {
                            clientId = cReader.GetGuid(0);
                            break;
                        }
                    }
                }

                if (clientId == Guid.Empty)
                {
                    clientId = Guid.NewGuid();
                    var parts = customerName.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    var firstName = parts.Length > 0 ? parts[0] : customerName.Trim();
                    var lastName = parts.Length > 1 ? parts[1] : "-";

                    await using var createClient = new MySqlCommand(
                        "INSERT INTO clients(id,last_name,first_name,phone_number,whatsapp_number,email) VALUES(@id,@last,@first,@phone,@wa,@email)",
                        connection, transaction);
                    createClient.Parameters.AddWithValue("@id", clientId.ToString());
                    createClient.Parameters.AddWithValue("@last", lastName);
                    createClient.Parameters.AddWithValue("@first", firstName);
                    createClient.Parameters.AddWithValue("@phone", phone.Trim());
                    createClient.Parameters.AddWithValue("@wa", (object?)whatsapp ?? DBNull.Value);
                    createClient.Parameters.AddWithValue("@email", (object?)email ?? DBNull.Value);
                    await createClient.ExecuteNonQueryAsync(ct);
                }
                else if (!string.IsNullOrWhiteSpace(email) || !string.IsNullOrWhiteSpace(whatsapp))
                {
                    await using var patchClient = new MySqlCommand(
                        "UPDATE clients SET email=COALESCE(email,@email), whatsapp_number=COALESCE(whatsapp_number,@wa) WHERE id=@id",
                        connection, transaction);
                    patchClient.Parameters.AddWithValue("@email", (object?)email ?? DBNull.Value);
                    patchClient.Parameters.AddWithValue("@wa", (object?)whatsapp ?? DBNull.Value);
                    patchClient.Parameters.AddWithValue("@id", clientId.ToString());
                    await patchClient.ExecuteNonQueryAsync(ct);
                }

                var total = items.Sum(x => x.UnitPrice * x.Quantity) + (isExpress ? expressSurcharge : 0m);
                var amountPaid = input?.AmountPaid ?? 0m;
                if (amountPaid < 0 || amountPaid > total)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.BadRequest(new { message = "L'acompte doit être compris entre 0 et le total du ticket." });
                }

                var ticketId = Guid.NewGuid();
                var ticketNumber = "TK-" + DateTime.Now.ToString("yyyyMMdd") + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
                var expectedPickup = (input?.ExpectedPickupAt ?? DateTime.Today.AddDays(isExpress ? 1 : 2)).Date;
                var combinedNotes = string.IsNullOrWhiteSpace(notes)
                    ? $"Commande Web {requestCode} · Ramassage : {pickupAddress}"
                    : $"Commande Web {requestCode} · Ramassage : {pickupAddress} · {notes}";

                await using (var insertTicket = new MySqlCommand(
                    "INSERT INTO tickets(id,ticket_number,client_id,created_by,is_express,express_surcharge,notes) VALUES(@id,@num,@client,@user,@express,@surcharge,@notes)",
                    connection, transaction))
                {
                    insertTicket.Parameters.AddWithValue("@id", ticketId.ToString());
                    insertTicket.Parameters.AddWithValue("@num", ticketNumber);
                    insertTicket.Parameters.AddWithValue("@client", clientId.ToString());
                    insertTicket.Parameters.AddWithValue("@user", user.Id.ToString());
                    insertTicket.Parameters.AddWithValue("@express", isExpress);
                    insertTicket.Parameters.AddWithValue("@surcharge", isExpress ? expressSurcharge : 0m);
                    insertTicket.Parameters.AddWithValue("@notes", combinedNotes.Length > 1000 ? combinedNotes[..1000] : combinedNotes);
                    await insertTicket.ExecuteNonQueryAsync(ct);
                }

                foreach (var item in items)
                {
                    var itemId = Guid.NewGuid();
                    await using var insertItem = new MySqlCommand(
                        "INSERT INTO ticket_items(id,ticket_id,category,description,quantity,unit_price,expected_pickup_at,status,treatments) VALUES(@id,@ticket,@cat,@desc,@qty,@price,@pickup,'Deposited',@treatments)",
                        connection, transaction);
                    insertItem.Parameters.AddWithValue("@id", itemId.ToString());
                    insertItem.Parameters.AddWithValue("@ticket", ticketId.ToString());
                    insertItem.Parameters.AddWithValue("@cat", item.Category);
                    insertItem.Parameters.AddWithValue("@desc", item.Description ?? "");
                    insertItem.Parameters.AddWithValue("@qty", item.Quantity);
                    insertItem.Parameters.AddWithValue("@price", item.UnitPrice);
                    insertItem.Parameters.AddWithValue("@pickup", expectedPickup);
                    insertItem.Parameters.AddWithValue("@treatments", JsonSerializer.Serialize(item.Treatments, JsonOptions));
                    await insertItem.ExecuteNonQueryAsync(ct);

                    await using var hist = new MySqlCommand(
                        "INSERT INTO operation_history(ticket_id,item_id,user_id,operation_type,details) VALUES(@ticket,@item,@user,'Deposit',JSON_OBJECT('category',@cat,'description',@desc,'quantity',@qty,'source','web'))",
                        connection, transaction);
                    hist.Parameters.AddWithValue("@ticket", ticketId.ToString());
                    hist.Parameters.AddWithValue("@item", itemId.ToString());
                    hist.Parameters.AddWithValue("@user", user.Id.ToString());
                    hist.Parameters.AddWithValue("@cat", item.Category);
                    hist.Parameters.AddWithValue("@desc", item.Description ?? "");
                    hist.Parameters.AddWithValue("@qty", item.Quantity);
                    await hist.ExecuteNonQueryAsync(ct);
                }

                if (amountPaid > 0)
                {
                    var method = new[] { "Cash", "MobileMoney", "BankTransfer", "Other" }.Contains(input?.PaymentMethod)
                        ? input!.PaymentMethod!
                        : "Cash";
                    await using var pay = new MySqlCommand(
                        "INSERT INTO payments(id,ticket_id,amount,method,created_by) VALUES(@id,@ticket,@amount,@method,@user)",
                        connection, transaction);
                    pay.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
                    pay.Parameters.AddWithValue("@ticket", ticketId.ToString());
                    pay.Parameters.AddWithValue("@amount", amountPaid);
                    pay.Parameters.AddWithValue("@method", method);
                    pay.Parameters.AddWithValue("@user", user.Id.ToString());
                    await pay.ExecuteNonQueryAsync(ct);
                }

                await using (var updatePickup = new MySqlCommand(
                    "UPDATE pickup_requests SET status='ConvertedToTicket', client_id=@client, ticket_id=@ticket WHERE id=@id",
                    connection, transaction))
                {
                    updatePickup.Parameters.AddWithValue("@client", clientId.ToString());
                    updatePickup.Parameters.AddWithValue("@ticket", ticketId.ToString());
                    updatePickup.Parameters.AddWithValue("@id", id.ToString());
                    await updatePickup.ExecuteNonQueryAsync(ct);
                }

                await transaction.CommitAsync(ct);
                return Results.Created("/api/tickets/" + ticketId, new { ticketId, ticketNumber, clientId, total });
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }
        });
    }

    public static async Task<(bool TicketReady, bool AutoEmailSent, string? AutoEmailInfo)> TryAutoNotifyReadyAsync(
        Guid ticketId,
        MySqlConnection connection,
        EmailNotificationService emailService,
        CancellationToken ct)
    {
        await using var checkCmd = new MySqlCommand("""
            SELECT t.ticket_number, CONCAT(c.first_name,' ',c.last_name), c.email, s.business_name, s.currency_code,
                   (SELECT COUNT(*) FROM ticket_items i WHERE i.ticket_id=t.id),
                   (SELECT COUNT(*) FROM ticket_items i WHERE i.ticket_id=t.id AND i.status<>'Ready')
            FROM tickets t
            JOIN clients c ON c.id=t.client_id
            JOIN pressing_settings s ON s.id=1
            WHERE t.id=@id
            """, connection);
        checkCmd.Parameters.AddWithValue("@id", ticketId.ToString());

        string number, clientName, businessName, currency;
        string? email;
        int totalItems, notReadyItems;
        await using (var reader = await checkCmd.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return (false, false, null);
            number = reader.GetString(0);
            clientName = reader.GetString(1);
            email = reader.IsDBNull(2) ? null : reader.GetString(2);
            businessName = reader.GetString(3);
            currency = reader.GetString(4);
            totalItems = reader.GetInt32(5);
            notReadyItems = reader.GetInt32(6);
        }

        if (totalItems == 0 || notReadyItems > 0)
            return (false, false, null);

        if (string.IsNullOrWhiteSpace(email))
            return (true, false, "Aucun e-mail renseigné pour ce client.");
        if (!emailService.IsConfigured)
            return (true, false, "E-mail automatique non configuré dans Paramètres > E-mail.");

        var articles = new List<string>();
        await using (var aCmd = new MySqlCommand(
            "SELECT category,SUM(quantity) FROM ticket_items WHERE ticket_id=@id GROUP BY category ORDER BY category",
            connection))
        {
            aCmd.Parameters.AddWithValue("@id", ticketId.ToString());
            await using var reader = await aCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                articles.Add(reader.GetInt32(1) + " " + reader.GetString(0));
        }

        decimal balance;
        await using (var bCmd = new MySqlCommand("""
            SELECT GREATEST(0, GREATEST(0, COALESCE((SELECT SUM(i.quantity*i.unit_price) FROM ticket_items i WHERE i.ticket_id=t.id),0)
                   + CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END - t.discount_amount)
                   - t.credit_used
                   - COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0))
            FROM tickets t WHERE t.id=@id
            """, connection))
        {
            bCmd.Parameters.AddWithValue("@id", ticketId.ToString());
            balance = Convert.ToDecimal(await bCmd.ExecuteScalarAsync(ct));
        }

        try
        {
            await emailService.SendReadyNoticeAsync(email, clientName, number, string.Join(", ", articles), businessName, balance, currency, ct);
            return (true, true, $"Alerte e-mail envoyée automatiquement à {email}.");
        }
        catch (Exception ex)
        {
            return (true, false, $"Échec de l'envoi automatique de l'e-mail : {ex.Message}");
        }
    }

    private static string[] AllowedTreatments() =>
        ["Lavage", "Rinçage", "Essorage", "Séchage", "Repassage", "Détachage", "Nettoyage à sec", "Pliage", "Amidonnage"];

    private static List<string> NormalizeTreatments(List<string>? values)
    {
        var allowed = AllowedTreatments();
        return (values ?? [])
            .Where(x => allowed.Contains(x, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => Array.FindIndex(allowed, a => a.Equals(x, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private static List<string> ParseTreatments(string? json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch { return []; }
    }

    private static List<PickupRequestItemDto> DeserializeItems(string? json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<PickupRequestItemDto>>(json, JsonOptions) ?? []; }
        catch { return []; }
    }

    private static string NormalizePhone(string phone) => new(phone.Where(char.IsDigit).ToArray());

    private static bool PhoneMatches(string storedDigits, string inputDigits)
    {
        if (storedDigits.Length == 0 || inputDigits.Length == 0) return false;
        if (storedDigits == inputDigits) return true;
        return inputDigits.Length >= 6 && (storedDigits.EndsWith(inputDigits, StringComparison.Ordinal) || inputDigits.EndsWith(storedDigits, StringComparison.Ordinal))
            || (inputDigits.Length >= 4 && storedDigits.EndsWith(inputDigits, StringComparison.Ordinal));
    }

    private static int MapPickupStage(string status) => status switch
    {
        "Pending" => 1,
        "Scheduled" => 2,
        "PickedUpByCourier" => 3,
        "ConvertedToTicket" => 4,
        _ => 0
    };

    private static string MapPickupLabel(string status) => status switch
    {
        "Pending" => "Demande reçue — en attente de planification",
        "Scheduled" => "Ramassage planifié",
        "PickedUpByCourier" => "Vêtements récupérés par le service de ramassage",
        "ConvertedToTicket" => "Prise en charge confirmée au pressing",
        "Cancelled" => "Demande annulée",
        _ => status
    };

    private static string MapItemStatusLabel(string status) => status switch
    {
        "Deposited" => "Déposé au pressing",
        "InProgress" => "En cours de traitement",
        "Ready" => "Prêt à récupérer",
        "PickedUp" => "Retiré",
        _ => status
    };

    private static (int Stage, string Label, bool Ready) ComputeTicketStage(List<PublicTrackedItemDto> items)
    {
        if (items.Count == 0) return (4, "Enregistrée", false);
        if (items.All(x => x.StatusCode == "PickedUp")) return (7, "Commande retirée — merci de votre confiance", false);
        if (items.All(x => x.StatusCode == "Ready" || x.StatusCode == "PickedUp") && items.Any(x => x.StatusCode == "Ready"))
            return (6, "Votre commande est prête ! Vous pouvez venir la récupérer.", true);
        if (items.Any(x => x.StatusCode is "InProgress" or "Ready"))
            return (5, "En cours de traitement dans nos ateliers", false);
        return (4, "Déposée au pressing — en attente de traitement", false);
    }
}

public sealed record PublicTariffDto(Guid Id, string Name, decimal Price);
public sealed record PublicCatalogDto(string BusinessName, string BusinessAddress, string BusinessPhone, string CurrencyCode, decimal ExpressSurcharge, bool ExpressEnabled, string[] Treatments, List<PublicTariffDto> Tariffs);
public sealed record PublicPickupItemInput(string Category, string? Description, int Quantity, List<string>? Treatments);
public sealed record PublicPickupInput(string CustomerName, string PhoneNumber, string? WhatsAppNumber, string? Email, string PickupAddress, DateTime PreferredPickupAt, bool IsExpress, List<PublicPickupItemInput> Items, string? Notes);
public sealed record PickupRequestItemDto(string Category, string Description, int Quantity, decimal UnitPrice, List<string> Treatments);
public sealed record PickupRequestAdminDto(Guid Id, string RequestCode, string CustomerName, string PhoneNumber, string? WhatsAppNumber, string? Email, string PickupAddress, DateTime PreferredPickupAt, bool IsExpress, List<PickupRequestItemDto> Items, decimal EstimatedTotal, string Notes, string Status, string? AssignedCourier, Guid? ClientId, Guid? TicketId, string? TicketNumber, DateTime CreatedAt);
public sealed record UpdatePickupStatusInput(string Status, string? AssignedCourier);
public sealed record ConvertPickupInput(decimal AmountPaid, string? PaymentMethod, DateTime? ExpectedPickupAt);
public sealed record PublicTrackedItemDto(string Category, string Description, int Quantity, decimal UnitPrice, DateTime? ExpectedPickupAt, string StatusLabel, string StatusCode, List<string> Treatments);
public sealed record PublicTrackingDto(string SourceType, string TrackingCode, string? TicketNumber, string CustomerName, string? PickupAddress, DateTime? PreferredPickupAt, string? AssignedCourier, int OverallStage, string OverallLabel, bool IsReadyForPickup, bool IsExpress, decimal TotalAmount, decimal PaidAmount, decimal BalanceAmount, string CurrencyCode, string BusinessName, string BusinessAddress, string BusinessPhone, DateTime CreatedAt, List<PublicTrackedItemDto> Items);
