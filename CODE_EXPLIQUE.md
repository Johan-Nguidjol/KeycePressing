# 📖 Explication du code — Keyce Pressing

> Ce document explique ligne par ligne les parties les plus importantes du code :  
> créer un ticket (commande), gérer les clients (CRUD), gérer les employés et la sécurité des sessions.

---

## 🗂️ Table des matières

1. [CRUD Client — Créer, lire, modifier, supprimer](#1-crud-client)
2. [Créer un ticket (commande)](#2-créer-un-ticket)
3. [Authentification et sessions](#3-authentification-et-sessions)
4. [Protection brute-force](#4-protection-brute-force)
5. [Comment le Desktop parle à l'API](#5-comment-le-desktop-parle-à-lapi)
6. [Formulaire de nouveau ticket (côté Desktop)](#6-formulaire-de-nouveau-ticket-côté-desktop)

---

## 1. CRUD Client

### Fichier : `Pressing.Lan.Api/Program.cs`

---

### 📋 Lire tous les clients (GET)

```csharp
app.MapGet("/api/clients", async (HttpContext context, SessionService sessions,
    DatabaseConnectionFactory database, CancellationToken ct) =>
{
    // 1. Vérifie que l'utilisateur est connecté
    if (sessions.GetSession(context) is null) return Results.Unauthorized();

    // 2. Ouvre une connexion MariaDB
    await using var connection = await database.OpenAsync(ct);

    // 3. Exécute la requête SQL
    await using var command = new MySqlCommand(
        "SELECT id,last_name,first_name,phone_number,whatsapp_number,email,created_at " +
        "FROM clients ORDER BY last_name,first_name LIMIT 1000",
        connection);

    // 4. Lit les résultats ligne par ligne
    await using var reader = await command.ExecuteReaderAsync(ct);
    var clients = new List<ClientDto>();
    while (await reader.ReadAsync(ct))
        clients.Add(new(
            reader.GetGuid(0),    // id
            reader.GetString(1),  // last_name
            reader.GetString(2),  // first_name
            reader.GetString(3),  // phone_number
            reader.IsDBNull(4) ? null : reader.GetString(4),  // whatsapp (optionnel)
            reader.IsDBNull(5) ? null : reader.GetString(5),  // email (optionnel)
            reader.GetDateTime(6) // created_at
        ));

    // 5. Retourne la liste en JSON
    return Results.Ok(clients);
});
```

> **Ce qui se passe** : l'API vérifie la session, interroge la table `clients`, lit jusqu'à 1 000 clients et les retourne triés par nom.

---

### ➕ Créer un client (POST)

```csharp
app.MapPost("/api/clients", async (ClientInput input, HttpContext context,
    SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();

    // Validation : nom, prénom et téléphone sont obligatoires
    if (!ValidClient(input))
        return Results.BadRequest(new { message = "Nom, prénom et téléphone sont obligatoires." });

    // Génère un identifiant unique pour ce nouveau client
    var id = Guid.NewGuid();

    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand(
        "INSERT INTO clients(id,last_name,first_name,phone_number,whatsapp_number,email) " +
        "VALUES(@id,@last,@first,@phone,@whatsapp,@email)",
        connection);

    // Ajoute les paramètres (protège contre les injections SQL)
    AddClientParameters(command, id, input);
    await command.ExecuteNonQueryAsync(ct);

    // Retourne HTTP 201 Created avec l'ID du nouveau client
    return Results.Created($"/api/clients/{id}", new { id });
});
```

> **Points clés** :
> - `Guid.NewGuid()` génère un identifiant universel unique (jamais de doublon)
> - Les `@paramètres` dans le SQL protègent contre les **injections SQL**
> - HTTP 201 indique que la ressource a été créée avec succès

---

### ✏️ Modifier un client (PUT)

```csharp
app.MapPut("/api/clients/{id:guid}", async (Guid id, ClientInput input, HttpContext context,
    SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    if (!ValidClient(input))
        return Results.BadRequest(new { message = "Nom, prénom et téléphone sont obligatoires." });

    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand(
        "UPDATE clients SET last_name=@last,first_name=@first,phone_number=@phone," +
        "whatsapp_number=@whatsapp,email=@email WHERE id=@id",
        connection);
    AddClientParameters(command, id, input);

    // Si 0 lignes modifiées → le client n'existe pas
    return await command.ExecuteNonQueryAsync(ct) == 0
        ? Results.NotFound()
        : Results.NoContent(); // HTTP 204 : succès sans corps de réponse
});
```

---

### 🗑️ Supprimer un client (DELETE)

```csharp
app.MapDelete("/api/clients/{id:guid}", async (Guid id, HttpContext context,
    SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();

    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand(
        "DELETE FROM clients WHERE id=@id", connection);
    command.Parameters.AddWithValue("@id", id.ToString());

    try
    {
        return await command.ExecuteNonQueryAsync(ct) == 0
            ? Results.NotFound()
            : Results.NoContent();
    }
    catch (MySqlException ex) when (ex.Number == 1451)
    {
        // Erreur 1451 : violation de clé étrangère
        // → le client a des tickets, on ne peut pas le supprimer
        return Results.Conflict(new
        {
            message = "Cette fiche possède des tickets et ne peut pas être supprimée."
        });
    }
});
```

> **Important** : MariaDB refuse la suppression si le client a des tickets (`FOREIGN KEY`). L'erreur `1451` est interceptée et retournée comme un message lisible.

---

## 2. Créer un ticket

### Fichier : `Pressing.Lan.Api/Program.cs` — endpoint `POST /api/tickets`

Créer un ticket est l'opération la plus complexe : elle insère plusieurs tables en une seule **transaction** atomique.

```csharp
app.MapPost("/api/tickets", async (CreateTicketInput input, HttpContext context,
    SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    var user = sessions.GetSession(context);
    if (user is null) return Results.Unauthorized();

    // ── VALIDATION ──────────────────────────────────────────────────────────
    // Doit avoir un client et entre 1 et 30 articles
    if (input.ClientId == Guid.Empty || input.Items is null || input.Items.Count is < 1 or > 30)
        return Results.BadRequest(new { message = "Sélectionne un client et ajoute entre 1 et 30 articles." });

    // Chaque article doit avoir une catégorie, un prix valide, une date, etc.
    if (input.Items.Any(item =>
        string.IsNullOrWhiteSpace(item.Category) ||
        item.UnitPrice < 0 ||
        item.Quantity < 1 || item.Quantity > 200 ||
        item.ExpectedPickupAt == default))
        return Results.BadRequest(new { message = "Vérifie la catégorie, le prix et la date des articles." });

    // ── FUSIONNE les doublons (même catégorie + même prix + même date) ──────
    var orderItems = input.Items
        .GroupBy(item => (item.Category.Trim().ToUpperInvariant(),
                          item.Description?.Trim().ToUpperInvariant(),
                          item.UnitPrice,
                          item.ExpectedPickupAt.Date))
        .Select(group => group.First() with { Quantity = group.Sum(i => i.Quantity) })
        .ToList();

    // ── CALCUL DU TOTAL ──────────────────────────────────────────────────────
    var total = orderItems.Sum(item => item.UnitPrice * item.Quantity)
              + (input.IsExpress ? input.ExpressSurcharge : 0m);

    // Génère le numéro de ticket : TK-20261128-A3B4C5D6
    var ticketId     = Guid.NewGuid();
    var ticketNumber = "TK-" + DateTime.Now.ToString("yyyyMMdd") + "-"
                     + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    // ── TRANSACTION : tout réussit ou tout est annulé ────────────────────────
    await using var connection  = await database.OpenAsync(ct);
    await using var transaction = await connection.BeginTransactionAsync(ct);
    try
    {
        // 1. Insère le ticket principal
        await using (var ticket = new MySqlCommand(
            "INSERT INTO tickets(id,ticket_number,client_id,created_by,is_express," +
            "express_surcharge,notes) VALUES(@id,@number,@client,@user,@express,@surcharge,@notes)",
            connection, transaction))
        {
            ticket.Parameters.AddWithValue("@id",       ticketId.ToString());
            ticket.Parameters.AddWithValue("@number",   ticketNumber);
            ticket.Parameters.AddWithValue("@client",   input.ClientId.ToString());
            ticket.Parameters.AddWithValue("@user",     user.Id.ToString()); // qui a créé le ticket
            ticket.Parameters.AddWithValue("@express",  input.IsExpress);
            ticket.Parameters.AddWithValue("@surcharge",input.IsExpress ? input.ExpressSurcharge : 0m);
            ticket.Parameters.AddWithValue("@notes",    input.Notes?.Trim() ?? "");
            await ticket.ExecuteNonQueryAsync(ct);
        }

        // 2. Insère chaque article + son historique
        foreach (var item in orderItems)
        {
            var itemId = Guid.NewGuid();

            // Insère l'article
            await using var insertItem = new MySqlCommand(
                "INSERT INTO ticket_items(id,ticket_id,category,description,quantity," +
                "photo_hash,unit_price,expected_pickup_at,status,treatments) " +
                "VALUES(@id,@ticket,@category,@description,@quantity,@photo,@price,@pickup,'Deposited',@treatments)",
                connection, transaction);
            insertItem.Parameters.AddWithValue("@id",          itemId.ToString());
            insertItem.Parameters.AddWithValue("@ticket",      ticketId.ToString());
            insertItem.Parameters.AddWithValue("@category",    item.Category.Trim());
            insertItem.Parameters.AddWithValue("@description", item.Description?.Trim() ?? "");
            insertItem.Parameters.AddWithValue("@quantity",    item.Quantity);
            insertItem.Parameters.AddWithValue("@price",       item.UnitPrice);
            insertItem.Parameters.AddWithValue("@pickup",      item.ExpectedPickupAt.Date);
            // Statut initial = "Deposited" (déposé, pas encore traité)
            await insertItem.ExecuteNonQueryAsync(ct);

            // Insère la ligne d'historique (traçabilité)
            await using var history = new MySqlCommand(
                "INSERT INTO operation_history(ticket_id,item_id,user_id,operation_type,details) " +
                "VALUES(@ticket,@item,@user,'Deposit',JSON_OBJECT('category',@category,'quantity',@quantity))",
                connection, transaction);
            history.Parameters.AddWithValue("@ticket",   ticketId.ToString());
            history.Parameters.AddWithValue("@item",     itemId.ToString());
            history.Parameters.AddWithValue("@user",     user.Id.ToString());
            history.Parameters.AddWithValue("@category", item.Category.Trim());
            history.Parameters.AddWithValue("@quantity", item.Quantity);
            await history.ExecuteNonQueryAsync(ct);
        }

        // 3. Enregistre l'acompte si > 0
        if (input.AmountPaid > 0)
        {
            await using var payment = new MySqlCommand(
                "INSERT INTO payments(id,ticket_id,amount,method,created_by) " +
                "VALUES(@id,@ticket,@amount,@method,@user)",
                connection, transaction);
            payment.Parameters.AddWithValue("@id",     Guid.NewGuid().ToString());
            payment.Parameters.AddWithValue("@ticket", ticketId.ToString());
            payment.Parameters.AddWithValue("@amount", input.AmountPaid);
            payment.Parameters.AddWithValue("@method", input.PaymentMethod); // Cash, MobileMoney…
            payment.Parameters.AddWithValue("@user",   user.Id.ToString());
            await payment.ExecuteNonQueryAsync(ct);
        }

        // 4. Valide toutes les insertions d'un coup
        await transaction.CommitAsync(ct);
        return Results.Created("/api/tickets/" + ticketId,
            new { ticketId, ticketNumber, itemIds = new List<Guid>(), total });
    }
    catch
    {
        // En cas d'erreur : annule TOUT (ni ticket, ni articles, ni paiement créés)
        await transaction.RollbackAsync(ct);
        throw;
    }
});
```

> **Pourquoi une transaction ?**  
> Si l'insertion du ticket réussit mais que l'insertion d'un article plante, la transaction **rollback** tout :  
> la base reste cohérente, pas de ticket "fantôme" sans articles.

---

## 3. Authentification et sessions

### Fichier : `Pressing.Lan.Api/Services/SessionService.cs`

```csharp
public async Task<StaffSession?> LoginAsync(string email, string password,
    string clientIp, CancellationToken ct = default)
{
    // 1. Vérifie si l'IP/email est bloqué (brute-force)
    if (IsLoginBlocked(clientIp, email, out var retryAfter))
        return null; // → HTTP 429 dans Program.cs

    await using var connection = await _db.OpenAsync(ct);

    // 2. Cherche l'utilisateur par email
    await using var cmd = new MySqlCommand(
        "SELECT id,full_name,password_hash,role,is_active FROM app_users WHERE email=@email",
        connection);
    cmd.Parameters.AddWithValue("@email", email.Trim().ToLowerInvariant());
    await using var reader = await cmd.ExecuteReaderAsync(ct);
    if (!await reader.ReadAsync(ct)) { RecordFailedLogin(clientIp, email); return null; }

    var userId       = reader.GetGuid(0);
    var fullName     = reader.GetString(1);
    var passwordHash = reader.GetString(2);
    var role         = reader.GetString(3);
    var isActive     = reader.GetBoolean(4);
    await reader.CloseAsync();

    // 3. Vérifie le mot de passe avec PBKDF2 (hash sécurisé)
    if (!isActive || !VerifyPassword(password, passwordHash))
    {
        RecordFailedLogin(clientIp, email); // comptabilise l'échec
        return null;
    }

    // 4. Génère un token aléatoire de 256 bits
    var token     = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    var tokenHash = HashToken(token); // SHA-256 du token (stocké en base, pas le token brut)
    var expiresAt = DateTimeOffset.UtcNow.AddDays(30);

    // 5. Stocke la session en base MariaDB
    await using var insert = new MySqlCommand(
        "INSERT INTO app_sessions(token_hash,user_id,expires_at) VALUES(@hash,@user,@exp)",
        connection);
    insert.Parameters.AddWithValue("@hash", tokenHash);
    insert.Parameters.AddWithValue("@user", userId.ToString());
    insert.Parameters.AddWithValue("@exp",  expiresAt.UtcDateTime);
    await insert.ExecuteNonQueryAsync(ct);

    // 6. Stocke aussi en cache mémoire (accès rapide)
    var session = new StaffSession(userId, email, fullName, role == "admin", token, expiresAt);
    _cache[tokenHash] = session;

    return session;
}
```

> **Pourquoi stocker le hash du token et pas le token lui-même ?**  
> Si la base de données est compromise, l'attaquant ne peut pas utiliser les hash — il lui faut le token original que seul le client possède.

---

## 4. Protection brute-force

### Fichier : `Pressing.Lan.Api/Services/SessionService.cs`

```csharp
// Mémorise les tentatives échouées par (IP + email)
private readonly ConcurrentDictionary<string, FailedLoginState> _failedLogins = new();

private void RecordFailedLogin(string ip, string email)
{
    var key   = $"{ip}:{email.ToLowerInvariant()}";
    var state = _failedLogins.GetOrAdd(key, _ => new FailedLoginState());
    state.Count++;
    state.LastAttempt = DateTimeOffset.UtcNow;

    // Après 5 échecs → verrouillage 5 minutes
    if (state.Count >= 5)
        state.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
}

public bool IsLoginBlocked(string ip, string email, out DateTimeOffset? retryAfter)
{
    retryAfter = null;
    var key = $"{ip}:{email.ToLowerInvariant()}";
    if (!_failedLogins.TryGetValue(key, out var state)) return false;

    if (state.LockedUntil.HasValue && DateTimeOffset.UtcNow < state.LockedUntil)
    {
        retryAfter = state.LockedUntil; // informe le client quand réessayer
        return true; // bloqué !
    }

    // Le verrou a expiré : remet à zéro
    if (state.LockedUntil.HasValue && DateTimeOffset.UtcNow >= state.LockedUntil)
        _failedLogins.TryRemove(key, out _);

    return false;
}
```

> **Dans `Program.cs`**, avant de tenter la connexion :
> ```csharp
> if (sessions.IsLoginBlocked(clientIp, body.Email, out var retryAfter))
>     return Results.Json(new { message = "Trop de tentatives. Réessaie dans 5 minutes." },
>         statusCode: 429); // HTTP 429 Too Many Requests
> ```

---

## 5. Comment le Desktop parle à l'API

### Fichier : `Pressing.Lan.Desktop/Services/PressingApiClient.cs`

Toutes les fenêtres WPF passent par ce service centralisé pour communiquer avec l'API.

```csharp
public sealed class PressingApiClient
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };
    public StaffSession? Session { get; private set; }

    // ── Connexion ────────────────────────────────────────────────────────────
    public async Task<StaffSession> LoginAsync(string email, string password,
        CancellationToken ct = default)
    {
        // Envoie POST /api/auth/login avec { email, password } en JSON
        using var response = await _http.PostAsJsonAsync("api/auth/login",
            new { email, password }, Json, ct);

        // Si HTTP 4xx/5xx → lance une exception avec le message d'erreur
        await EnsureSuccessAsync(response, "E-mail ou mot de passe incorrect.", ct);

        // Désérialise la réponse JSON en objet StaffSession
        Session = await response.Content.ReadFromJsonAsync<StaffSession>(Json, ct)
                  ?? throw new HttpRequestException("Réponse invalide.");

        // Stocke le token Bearer pour toutes les requêtes suivantes
        _http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", Session.Token);
        return Session;
    }

    // ── Créer un ticket ──────────────────────────────────────────────────────
    public async Task<TicketCreated> CreateTicketAsync(CreateTicketRequest request,
        CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("api/tickets", request, Json, ct);
        await EnsureSuccessAsync(response, "Impossible de créer le ticket.", ct);
        return await response.Content.ReadFromJsonAsync<TicketCreated>(Json, ct)
               ?? throw new HttpRequestException("Réponse invalide.");
    }

    // ── Gestion des erreurs centralisée ─────────────────────────────────────
    private static async Task EnsureSuccessAsync(HttpResponseMessage response,
        string fallback, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        try
        {
            // Essaie de lire le message d'erreur retourné par l'API
            using var doc = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(ct), default, ct);
            var root = doc.RootElement;
            var message = root.TryGetProperty("message", out var msg)
                ? msg.GetString()
                : null;
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(message) ? fallback : message);
        }
        catch (JsonException) { throw new HttpRequestException(fallback); }
    }
}
```

> **Toutes les fenêtres WPF utilisent ce client** : elles appellent une méthode, `PressingApiClient` fait la requête HTTP et retourne l'objet désérialisé. Les erreurs remontent sous forme d'exceptions et sont affichées à l'utilisateur.

---

## 6. Formulaire de nouveau ticket (côté Desktop)

### Fichier : `Pressing.Lan.Desktop/NewOperationWindow.xaml.cs`

```csharp
// Bouton "Ajouter l'article" → ajoute une ligne dans la liste
private void AddItem_Click(object sender, RoutedEventArgs e)
{
    // Récupère la catégorie tarifaire sélectionnée
    if (CategoryCombo.SelectedItem is not TariffRecord tariff) return;

    // Parse le prix (supporte la virgule et le point)
    if (!TryReadMoney(PriceInput.Text, out var price) || price < 0) { /*erreur*/ return; }

    // Parse la quantité
    if (!int.TryParse(QuantityInput.Text, out var qty) || qty < 1 || qty > 200) { /*erreur*/ return; }

    // Si le même article (même catégorie + prix + date) existe déjà dans la liste
    // → incrémente la quantité au lieu d'ajouter une ligne en double
    var duplicateIndex = _items.ToList().FindIndex(x =>
        string.Equals(x.Category, tariff.Name, StringComparison.OrdinalIgnoreCase) &&
        x.UnitPrice == price &&
        x.ExpectedPickupAt.Date == PickupDate.SelectedDate!.Value.Date);

    if (duplicateIndex >= 0)
        _items[duplicateIndex] = _items[duplicateIndex] with { Quantity = _items[duplicateIndex].Quantity + qty };
    else
        _items.Add(new NewOperationItem(tariff.Name, description, qty, price, pickup, photoHash, photoName, treatments));

    UpdateTotal(); // recalcule le total affiché
}

// Bouton "Créer le ticket" → valide et renvoie la requête à MainWindow
private void Create_Click(object sender, RoutedEventArgs e)
{
    if (ClientCombo.SelectedItem is not ClientRecord client) { /*erreur*/ return; }
    if (_items.Count == 0) { /*erreur*/ return; }
    if (!TryReadMoney(PaidAmountInput.Text, out var paid) || paid < 0 || paid > Total) { /*erreur*/ return; }

    var method = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";

    // Construit la requête et la retourne à MainWindow via DialogResult = true
    Request = new NewOperationRequest(
        client, ExpressCheck.IsChecked == true, _expressSurcharge,
        _items.Select(x => new CreateTicketItemRequest(
            x.Category, x.Description, x.Quantity, x.UnitPrice,
            x.ExpectedPickupAt.Date, x.PhotoHash, x.Treatments)).ToArray(),
        paid, method, NotesInput.Text.Trim());

    DialogResult = true; // ferme la fenêtre et indique succès
}
```

> **Dans `MainWindow.cs`**, après `DialogResult = true` :
> ```csharp
> var dlg = new NewOperationWindow(clients, tariffs, settings, selectedClient);
> if (dlg.ShowDialog() != true) return; // utilisateur a annulé
>
> // Envoie la requête à l'API
> var result = await _api.CreateTicketAsync(new CreateTicketRequest(
>     dlg.Request.Client.Id, dlg.Request.IsExpress, dlg.Request.ExpressSurcharge,
>     dlg.Request.AmountPaid, dlg.Request.PaymentMethod,
>     dlg.Request.Items, dlg.Request.Notes));
>
> MessageBox.Show($"Ticket {result.TicketNumber} créé. Total : {result.Total:N0} FCFA");
> ```

---

## 🧩 Résumé des flux principaux

```
Utilisateur         Desktop (WPF)              API (ASP.NET)         MariaDB
    │                    │                           │                    │
    │── Saisit ticket ──►│                           │                    │
    │                    │── POST /api/tickets ─────►│                    │
    │                    │                           │── BEGIN TRANSACTION►│
    │                    │                           │── INSERT tickets ──►│
    │                    │                           │── INSERT items ────►│
    │                    │── TicketCreated ◄─────────│── COMMIT ──────────►│
    │◄─ Numéro ticket ───│                           │                    │
```
