using Pressing.Lan.Api.Services;
using MySqlConnector;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

// Point d'entrée de l'API LAN KeycePressing : configuration des services, middlewares et endpoints REST.
var webRootCandidates = new[]
{
    Path.Combine(AppContext.BaseDirectory, "wwwroot"),
    Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"),
    Path.Combine(Directory.GetCurrentDirectory(), "Pressing.Lan.Api", "wwwroot")
};
var resolvedWebRoot = webRootCandidates.FirstOrDefault(Directory.Exists);
var builder = resolvedWebRoot is not null
    ? WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, WebRootPath = resolvedWebRoot })
    : WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();
builder.Services.AddSingleton<DatabaseConnectionFactory>();
builder.Services.AddSingleton<SessionService>();
builder.Services.AddHostedService<SessionCleanupWorker>();
builder.Services.AddSingleton<DatabaseBackupService>();
builder.Services.AddHostedService<DatabaseBackupWorker>();
var protectionDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PressingPro","ProtectionKeys");
Directory.CreateDirectory(protectionDirectory);
var protection=builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(protectionDirectory)).SetApplicationName("PressingPro");
if(OperatingSystem.IsWindows())protection.ProtectKeysWithDpapi();
builder.Services.AddSingleton<EmailNotificationService>();
builder.Services.AddSingleton<LicenseService>();
builder.Services.AddHttpClient("OpenRouter", client => client.Timeout = TimeSpan.FromSeconds(45));
builder.Services.AddSingleton<AgentToolsExecutor>();
builder.Services.AddSingleton<AssistantHistoryService>();
builder.Services.AddSingleton<OpenRouterAssistantService>();
var lanCerts = new LanCertificateService();
builder.Services.AddSingleton(lanCerts);
var configuredUrls = builder.Configuration["URLS"] ?? builder.Configuration["PressingServer:Urls"];
if (string.IsNullOrWhiteSpace(configuredUrls))
{
    builder.WebHost.ConfigureKestrel(options =>
    {
        options.ListenAnyIP(5071);
        options.ListenAnyIP(5443, listenOptions =>
        {
            listenOptions.UseHttps(lanCerts.GetOrCreateServerCertificate());
        });
    });
}
builder.Services.AddResponseCompression();
var app = builder.Build();
app.UseResponseCompression();
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.UseDefaultFiles();
app.UseStaticFiles();

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    if (context.Request.Path.StartsWithSegments("/api/auth") || context.Request.Path.StartsWithSegments("/api/admin"))
    {
        context.Response.Headers.CacheControl = "no-store";
    }
    var sessions = context.RequestServices.GetRequiredService<SessionService>();
    await sessions.ResolveAsync(context, context.RequestAborted);

    var path = context.Request.Path;
    if (path.StartsWithSegments("/api")
        && !path.StartsWithSegments("/api/health")
        && !path.StartsWithSegments("/api/license")
        && !path.StartsWithSegments("/api/auth/setup-required")
        && !path.StartsWithSegments("/api/auth/login")
        && !path.StartsWithSegments("/api/auth/logout")
        && !path.StartsWithSegments("/api/public/https-info"))
    {
        var licenses = context.RequestServices.GetRequiredService<LicenseService>();
        var lic = licenses.GetStatus();
        if (!lic.IsValid)
        {
            context.Response.StatusCode = StatusCodes.Status402PaymentRequired;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new
            {
                code = "LICENSE_REQUIRED",
                status = lic.Status,
                machineId = lic.MachineId,
                message = lic.Message
            }, context.RequestAborted);
            return;
        }
    }

    await next();
});

app.MapGet("/api/health", async (DatabaseConnectionFactory database, CancellationToken ct) =>
{
    try
    {
        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync(ct);
        return Results.Ok(new { status = "ok", database = "connected" });
    }
    catch (Exception ex) when (ex is MySqlException or InvalidOperationException)
    {
        return Results.Problem("API joignable, mais connexion MariaDB refusée. Vérifie le mot de passe MariaDB de pressing_app configuré pour l’API.", statusCode: 503);
    }
});

app.MapGet("/api/auth/setup-required", async (SessionService sessions, CancellationToken ct) =>
{
    try
    {
        var required = await sessions.AdminSelectionAvailableAsync(ct);
        var registrationOpen = await sessions.IsPublicRegistrationAllowedAsync(ct);
        return Results.Ok(new { required, registrationOpen });
    }
    catch (Exception ex) when (ex is MySqlException or InvalidOperationException)
    {
        return Results.Problem("Connexion MariaDB indisponible. Vérifie le compte pressing_app et le mot de passe utilisé par l’API.", statusCode: 503);
    }
});

app.MapPost("/api/auth/register", async (RegisterInput input, HttpContext context, SessionService sessions, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(input.FullName) || !ValidEmail(input.Email) || input.Password.Length < 10)
        return Results.BadRequest(new { message = "Nom, e-mail valide et mot de passe d’au moins 10 caractères requis." });
    try
    {
        if (!await sessions.IsPublicRegistrationAllowedAsync(ct))
            return Results.Json(new { message = "Les inscriptions publiques sont fermées. Demande à l’administrateur de créer ton compte." }, statusCode: StatusCodes.Status403Forbidden);
        await sessions.RegisterEmployeeAsync(input.Email, input.FullName, input.Password, ct);
        var session = await sessions.LoginAsync(input.Email, input.Password, context.Connection.RemoteIpAddress?.ToString(), ct);
        return session is null ? Results.Problem("Compte créé, mais ouverture de session impossible.", statusCode: 500) : Results.Created("/api/auth/register", session);
    }
    catch (MySqlException ex) when (ex.Number == 1062) { return Results.Conflict(new { message = "Cette adresse e-mail possède déjà un compte." }); }
    catch (MySqlException) { return Results.Problem("Inscription impossible : la base MariaDB n’est pas accessible.", statusCode: 503); }
});

app.MapPost("/api/auth/login", async (LoginInput input, HttpContext context, SessionService sessions, CancellationToken ct) =>
{
    var clientIp = context.Connection.RemoteIpAddress?.ToString();
    if (sessions.IsLoginBlocked(clientIp, input.Email, out var retryAfter))
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes));
        return Results.Json(new { message = $"Trop de tentatives de connexion échouées. Réessaie dans {minutes} minute(s)." }, statusCode: StatusCodes.Status429TooManyRequests);
    }
    try
    {
        var session = await sessions.LoginAsync(input.Email, input.Password, clientIp, ct);
        return session is null ? Results.Unauthorized() : Results.Ok(session);
    }
    catch (Exception ex) when (ex is MySqlException or InvalidOperationException)
    {
        return Results.Problem("Connexion MariaDB indisponible. Vérifie la configuration de la base sur le poste hôte.", statusCode: 503);
    }
});

app.MapPost("/api/auth/logout", async (HttpContext context, SessionService sessions, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    await sessions.LogoutAsync(context, ct);
    return Results.NoContent();
});

app.MapPost("/api/auth/change-password", async (ChangePasswordInput input, HttpContext context, SessionService sessions, CancellationToken ct) =>
{
    var user = sessions.GetSession(context);
    if (user is null) return Results.Unauthorized();
    if (string.IsNullOrWhiteSpace(input.CurrentPassword) || input.NewPassword.Length < 10)
        return Results.BadRequest(new { message = "Le nouveau mot de passe doit contenir au moins 10 caractères." });
    var updated = await sessions.ChangePasswordAsync(user.Id, input.CurrentPassword, input.NewPassword, ct);
    return updated ? Results.NoContent() : Results.BadRequest(new { message = "Le mot de passe actuel est incorrect." });
});

app.MapPost("/api/auth/claim-first-admin", async (HttpContext context, SessionService sessions, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    try
    {
        var session = await sessions.ClaimFirstAdminAsync(context, ct);
        return session is null ? Results.Conflict(new { message = "Un administrateur a déjà été désigné." }) : Results.Ok(session);
    }
    catch (Exception ex) when (ex is MySqlException or InvalidOperationException)
    {
        return Results.Problem("Impossible de désigner l’administrateur. Vérifie le schéma MariaDB.", statusCode: 503);
    }
});

app.MapGet("/api/clients", async (HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand("SELECT id,last_name,first_name,phone_number,whatsapp_number,email,created_at FROM clients ORDER BY last_name,first_name LIMIT 1000", connection);
    await using var reader = await command.ExecuteReaderAsync(ct);
    var clients = new List<ClientDto>();
    while (await reader.ReadAsync(ct)) clients.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetDateTime(6)));
    return Results.Ok(clients);
});

app.MapPost("/api/clients", async (ClientInput input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    if (!ValidClient(input)) return Results.BadRequest(new { message = "Nom, prénom et téléphone sont obligatoires." });
    var id = Guid.NewGuid();
    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand("INSERT INTO clients(id,last_name,first_name,phone_number,whatsapp_number,email) VALUES(@id,@last,@first,@phone,@whatsapp,@email)", connection);
    AddClientParameters(command, id, input);
    await command.ExecuteNonQueryAsync(ct);
    return Results.Created($"/api/clients/{id}", new { id });
});

app.MapPut("/api/clients/{id:guid}", async (Guid id, ClientInput input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    if (!ValidClient(input)) return Results.BadRequest(new { message = "Nom, prénom et téléphone sont obligatoires." });
    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand("UPDATE clients SET last_name=@last,first_name=@first,phone_number=@phone,whatsapp_number=@whatsapp,email=@email WHERE id=@id", connection);
    AddClientParameters(command, id, input);
    return await command.ExecuteNonQueryAsync(ct) == 0 ? Results.NotFound() : Results.NoContent();
});

app.MapDelete("/api/clients/{id:guid}", async (Guid id, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand("DELETE FROM clients WHERE id=@id", connection);
    command.Parameters.AddWithValue("@id", id.ToString());
    try { return await command.ExecuteNonQueryAsync(ct) == 0 ? Results.NotFound() : Results.NoContent(); }
    catch (MySqlException ex) when (ex.Number == 1451) { return Results.Conflict(new { message = "Cette fiche possède des tickets et ne peut pas être supprimée." }); }
});

app.MapPost("/api/admin/employees", async (RegisterInput input, HttpContext context, SessionService sessions, CancellationToken ct) =>
{
    var user = sessions.GetSession(context);
    if (user is null) return Results.Unauthorized();
    if (!user.IsAdmin) return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (!ValidEmail(input.Email) || string.IsNullOrWhiteSpace(input.FullName) || input.Password.Length < 10)
        return Results.BadRequest(new { message = "Nom, e-mail et mot de passe d’au moins 10 caractères requis." });
    try { await sessions.CreateEmployeeAsync(input.Email, input.FullName, input.Password, ct); return Results.Created("/api/admin/employees", new { input.Email }); }
    catch (MySqlException ex) when (ex.Number == 1062) { return Results.Conflict(new { message = "Cette adresse e-mail existe déjà." }); }
});

app.MapGet("/api/admin/backups", async (HttpContext context, SessionService sessions, DatabaseBackupService backups, CancellationToken ct) =>
{
    var user = sessions.GetSession(context);
    if (user is null) return Results.Unauthorized();
    if (!user.IsAdmin) return Results.StatusCode(403);
    return Results.Ok(await backups.GetOverviewAsync(ct));
});

app.MapPut("/api/admin/backups/schedule", async (BackupScheduleInput input, HttpContext context, SessionService sessions, DatabaseBackupService backups, CancellationToken ct) =>
{
    var user = sessions.GetSession(context);
    if (user is null) return Results.Unauthorized();
    if (!user.IsAdmin) return Results.StatusCode(403);
    try { return Results.Ok(await backups.SaveScheduleAsync(input, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
});

app.MapPost("/api/admin/backups", async (HttpContext context, SessionService sessions, DatabaseBackupService backups, CancellationToken ct) =>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(403);
    try { var backup=await backups.CreateAsync(ct, isAutomatic: false);return Results.Ok(new { backup.FileName, backup.CreatedAt, backup.Directory }); }
    catch(InvalidOperationException ex){return Results.Problem(ex.Message,statusCode:503);}
});

app.MapGet("/api/admin/email-settings",(HttpContext context,SessionService sessions,EmailNotificationService email)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(403);
    return Results.Ok(new{sender=email.SenderAddress,configured=email.IsConfigured,server="smtp.mail.me.com",port=587});
});

app.MapPut("/api/admin/email-settings",async(EmailAppPasswordInput input,HttpContext context,SessionService sessions,EmailNotificationService email,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(403);
    if(string.IsNullOrWhiteSpace(input.AppPassword)||input.AppPassword.Trim().Length<8||input.AppPassword.Length>128)return Results.BadRequest(new{message="Saisis un mot de passe spécifique Apple valide."});
    await email.SaveAppPasswordAsync(input.AppPassword.Trim(),ct);return Results.NoContent();
});

app.MapPost("/api/tickets/{id:guid}/notify-ready-email", async (Guid id,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,EmailNotificationService email,CancellationToken ct)=>
{
    if(sessions.GetSession(context)is null)return Results.Unauthorized();
    await using var connection=await database.OpenAsync(ct);
    await using var ticket=new MySqlCommand("SELECT t.ticket_number,CONCAT(c.first_name,' ',c.last_name),c.email,s.business_name,(SELECT COUNT(*) FROM ticket_items i WHERE i.ticket_id=t.id AND i.status<>'Ready') FROM tickets t JOIN clients c ON c.id=t.client_id JOIN pressing_settings s ON s.id=1 WHERE t.id=@id",connection);
    ticket.Parameters.AddWithValue("@id",id.ToString());
    string number,name,to,business;
    await using(var reader=await ticket.ExecuteReaderAsync(ct))
    {
        if(!await reader.ReadAsync(ct))return Results.NotFound();
        number=reader.GetString(0);name=reader.GetString(1);if(reader.IsDBNull(2))return Results.BadRequest(new{message="Cette fiche client ne contient pas d’adresse e-mail."});to=reader.GetString(2);business=reader.GetString(3);
        if(reader.GetInt32(4)>0)return Results.Conflict(new{message="Cette commande contient encore des articles qui ne sont pas prêts."});
    }
    var articles=new List<string>();
    await using(var command=new MySqlCommand("SELECT category,SUM(quantity) FROM ticket_items WHERE ticket_id=@id GROUP BY category ORDER BY category",connection)){command.Parameters.AddWithValue("@id",id.ToString());await using var reader=await command.ExecuteReaderAsync(ct);while(await reader.ReadAsync(ct))articles.Add(reader.GetInt32(1)+" "+reader.GetString(0));}
    decimal balance;string currency;
    await using(var amountCommand=new MySqlCommand("SELECT GREATEST(0, COALESCE((SELECT SUM(i.quantity*i.unit_price) FROM ticket_items i WHERE i.ticket_id=t.id),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount)-t.credit_used-COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0),s.currency_code FROM tickets t JOIN pressing_settings s ON s.id=1 WHERE t.id=@id",connection)){amountCommand.Parameters.AddWithValue("@id",id.ToString());await using var reader=await amountCommand.ExecuteReaderAsync(ct);await reader.ReadAsync(ct);balance=Math.Max(0m, reader.GetDecimal(0));currency=reader.GetString(1);}
    try{await email.SendReadyNoticeAsync(to,name,number,string.Join(", ",articles),business,balance,currency,ct);return Results.Ok(new{message="E-mail remis au serveur iCloud.",to,sender=email.SenderAddress,balance,currency});}
    catch(InvalidOperationException ex){return Results.Problem(ex.Message,statusCode:503);}
    catch(System.Net.Mail.SmtpException){return Results.Problem("iCloud a refusé l’envoi. Vérifie le mot de passe spécifique aux apps Apple et la connexion Internet du poste serveur.",statusCode:502);}
});

app.MapGet("/api/assistant/insights",async(HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();
    await using var connection=await database.OpenAsync(ct);
    var insights=new List<AssistantInsightDto>();
    await using(var command=new MySqlCommand("SELECT COUNT(DISTINCT CASE WHEN i.status='Ready' THEN t.id END),COALESCE(SUM(CASE WHEN i.status='Ready' THEN i.quantity ELSE 0 END),0),COALESCE(SUM(CASE WHEN i.expected_pickup_at<CURDATE() AND i.status<>'PickedUp' THEN i.quantity ELSE 0 END),0) FROM tickets t JOIN ticket_items i ON i.ticket_id=t.id",connection))
    {
        await using var reader=await command.ExecuteReaderAsync(ct);await reader.ReadAsync(ct);var readyTickets=reader.GetInt64(0);var readyPieces=reader.GetInt64(1);var latePieces=reader.GetInt64(2);
        insights.Add(readyTickets>0?new("Retraits", "Commandes prêtes à récupérer",$"{readyTickets} commande(s), soit {readyPieces} article(s), sont entièrement ou partiellement prêtes.","Normal"):new("Retraits","Aucune commande prête","Aucun article n’est actuellement au statut Prêt.","Positif"));
        insights.Add(latePieces>0?new("Priorité","Articles en retard",$"{latePieces} article(s) ont dépassé leur date de retrait prévue. Priorité suggérée : contacter les clients concernés.","Urgent"):new("Priorité","Pas de retard détecté","Les articles non retirés sont dans les délais prévus.","Positif"));
    }
    await using(var command=new MySqlCommand("SELECT category,COALESCE(SUM(quantity),0) FROM ticket_items WHERE deposited_at>=DATE_SUB(CURDATE(),INTERVAL 30 DAY) GROUP BY category ORDER BY SUM(quantity) DESC LIMIT 1",connection))
    {
        await using var reader=await command.ExecuteReaderAsync(ct);if(await reader.ReadAsync(ct))insights.Add(new("Tendance","Prestation la plus demandée",reader.GetString(0)+" arrive en tête avec "+reader.GetInt64(1)+" article(s) déposés sur les 30 derniers jours.","Normal"));else insights.Add(new("Tendance","Pas encore assez d’historique","Les tendances apparaîtront après les premiers dépôts.","Info"));
    }
    if(user.IsAdmin)
    {
        const string debtSql="SELECT COUNT(*),COALESCE(SUM(balance),0) FROM (SELECT t.id,GREATEST(0, GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount)-t.credit_used-COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)) balance FROM tickets t LEFT JOIN ticket_items i ON i.ticket_id=t.id WHERE EXISTS(SELECT 1 FROM ticket_items r WHERE r.ticket_id=t.id AND r.status='Ready') AND NOT EXISTS(SELECT 1 FROM ticket_items n WHERE n.ticket_id=t.id AND n.status<>'Ready') GROUP BY t.id,t.is_express,t.express_surcharge,t.discount_amount,t.credit_used HAVING balance>0) due";
        await using var command=new MySqlCommand(debtSql,connection);await using var reader=await command.ExecuteReaderAsync(ct);await reader.ReadAsync(ct);var count=reader.GetInt64(0);var balance=reader.GetDecimal(1);
        insights.Add(count>0?new("Encaissement","Soldes à régler au retrait",$"{count} commande(s) prête(s) ont encore un solde, pour un total de {balance:N0} FCFA.","Attention"):new("Encaissement","Aucun solde sur les commandes prêtes","Les commandes prêtes sont réglées.","Positif"));
    }
    return Results.Ok(insights);
});

app.MapGet("/api/admin/employees", async (HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(StatusCodes.Status403Forbidden);
    await using var connection=await database.OpenAsync(ct);await using var command=new MySqlCommand("SELECT id,email,full_name,role,is_active,created_at FROM app_users ORDER BY role,full_name",connection);await using var reader=await command.ExecuteReaderAsync(ct);var employees=new List<EmployeeDto>();while(await reader.ReadAsync(ct))employees.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetBoolean(4),reader.GetDateTime(5)));return Results.Ok(employees);
});

app.MapPut("/api/admin/employees/{id:guid}",async(Guid id,EmployeeUpdateInput input,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(StatusCodes.Status403Forbidden);
    if(string.IsNullOrWhiteSpace(input.FullName)||input.FullName.Length>160||!ValidEmail(input.Email))return Results.BadRequest(new{message="Nom complet et adresse e-mail valides obligatoires."});
    await using var connection=await database.OpenAsync(ct);await using var command=new MySqlCommand("UPDATE app_users SET full_name=@name,email=@email WHERE id=@id AND role='employee'",connection);command.Parameters.AddWithValue("@name",input.FullName.Trim());command.Parameters.AddWithValue("@email",input.Email.Trim());command.Parameters.AddWithValue("@id",id.ToString());try{return await command.ExecuteNonQueryAsync(ct)==0?Results.NotFound():Results.NoContent();}catch(MySqlException ex) when(ex.Number==1062){return Results.Conflict(new{message="Cette adresse e-mail est déjà utilisée."});}
});

app.MapDelete("/api/admin/employees/{id:guid}",async(Guid id,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(StatusCodes.Status403Forbidden);
    await using var connection=await database.OpenAsync(ct);await using var command=new MySqlCommand("UPDATE app_users SET is_active=FALSE WHERE id=@id AND role='employee'",connection);command.Parameters.AddWithValue("@id",id.ToString());
    if(await command.ExecuteNonQueryAsync(ct)==0)return Results.NotFound();
    await sessions.RevokeUserSessionsAsync(id,ct);
    return Results.NoContent();
});

app.MapPut("/api/admin/employees/{id:guid}/reactivate",async(Guid id,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(StatusCodes.Status403Forbidden);
    await using var connection=await database.OpenAsync(ct);await using var command=new MySqlCommand("UPDATE app_users SET is_active=TRUE WHERE id=@id AND role='employee'",connection);command.Parameters.AddWithValue("@id",id.ToString());
    return await command.ExecuteNonQueryAsync(ct)==0?Results.NotFound():Results.NoContent();
});

app.MapPut("/api/admin/employees/{id:guid}/reset-password",async(Guid id,ResetEmployeePasswordInput input,HttpContext context,SessionService sessions,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(StatusCodes.Status403Forbidden);
    if(string.IsNullOrWhiteSpace(input.NewPassword)||input.NewPassword.Length<10)return Results.BadRequest(new{message="Le nouveau mot de passe doit contenir au moins 10 caractères."});
    return await sessions.ResetEmployeePasswordAsync(id,input.NewPassword,ct)?Results.NoContent():Results.NotFound();
});

app.MapGet("/api/pressing-settings", async (HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand("SELECT business_name,business_address,business_phone,currency_code,express_surcharge,express_enabled,multiple_pickup_dates_enabled FROM pressing_settings WHERE id=1", connection);
    await using var reader = await command.ExecuteReaderAsync(ct);
    if (!await reader.ReadAsync(ct)) return Results.Ok(new PressingSettingsDto("L’Atelier du Lavage","","","FCFA",1000m,true,true));
    return Results.Ok(new PressingSettingsDto(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetDecimal(4),reader.GetBoolean(5),reader.GetBoolean(6)));
});
app.MapGet("/api/tariffs", async (HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    await using var connection = await database.OpenAsync(ct);
    await using var command = new MySqlCommand("SELECT id,name,price,is_active,display_order FROM pricing_categories ORDER BY display_order,name", connection);
    await using var reader = await command.ExecuteReaderAsync(ct);
    var rows = new List<TariffDto>();
    while (await reader.ReadAsync(ct)) rows.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetDecimal(2), reader.GetBoolean(3), reader.GetInt32(4)));
    return Results.Ok(rows);
});

app.MapGet("/api/dashboard", async (HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();
    await using var connection=await database.OpenAsync(ct);
    const string sql="SELECT (SELECT COUNT(*) FROM clients),(SELECT COUNT(*) FROM tickets WHERE created_at>=CURDATE() AND created_at<DATE_ADD(CURDATE(),INTERVAL 1 DAY)),(SELECT COALESCE(SUM(quantity),0) FROM ticket_items WHERE status='InProgress'),(SELECT COALESCE(SUM(quantity),0) FROM ticket_items WHERE status='Ready'),(SELECT COALESCE(SUM(quantity),0) FROM ticket_items WHERE expected_pickup_at<CURDATE() AND status<>'PickedUp')";
    await using var command=new MySqlCommand(sql,connection);await using var r=await command.ExecuteReaderAsync(ct);await r.ReadAsync(ct);
    var clients=r.GetInt64(0);var today=r.GetInt64(1);var processing=r.GetInt64(2);var ready=r.GetInt64(3);var overdue=r.GetInt64(4);await r.CloseAsync();
    decimal? collected=null;decimal? outstanding=null;
    if(user.IsAdmin){await using var money=new MySqlCommand("SELECT COALESCE((SELECT SUM(amount) FROM payments WHERE paid_at>=CURDATE() AND paid_at<DATE_ADD(CURDATE(),INTERVAL 1 DAY)),0),COALESCE((SELECT SUM(balance) FROM (SELECT GREATEST(0, GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount)-t.credit_used-COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)) AS balance FROM tickets t LEFT JOIN ticket_items i ON i.ticket_id=t.id GROUP BY t.id,t.express_surcharge,t.is_express,t.discount_amount,t.credit_used HAVING balance>0) q),0)",connection);await using var mr=await money.ExecuteReaderAsync(ct);await mr.ReadAsync(ct);collected=mr.GetDecimal(0);outstanding=mr.GetDecimal(1);}
    return Results.Ok(new DashboardDto(clients,today,processing,ready,overdue,collected,outstanding,user.IsAdmin));
});

app.MapGet("/api/clients/{id:guid}/summary",async(Guid id,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    if(sessions.GetSession(context)is null)return Results.Unauthorized();await using var connection=await database.OpenAsync(ct);
    await using var summary=new MySqlCommand("SELECT COUNT(*),COALESCE(SUM(total),0),COALESCE(SUM(paid+credit_used),0),COALESCE(SUM(balance),0) FROM (SELECT t.id,GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount) total,COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0) paid,t.credit_used,GREATEST(0, GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount)-t.credit_used-COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)) balance FROM tickets t LEFT JOIN ticket_items i ON i.ticket_id=t.id WHERE t.client_id=@id GROUP BY t.id,t.is_express,t.express_surcharge,t.discount_amount,t.credit_used) q",connection);summary.Parameters.AddWithValue("@id",id.ToString());await using var r=await summary.ExecuteReaderAsync(ct);await r.ReadAsync(ct);var count=r.GetInt64(0);var total=r.GetDecimal(1);var paid=r.GetDecimal(2);var balance=r.GetDecimal(3);await r.CloseAsync();
    await using var clientCheck=new MySqlCommand("SELECT loyalty_points,credit_balance FROM clients WHERE id=@id",connection);clientCheck.Parameters.AddWithValue("@id",id.ToString());
    int loyaltyPoints; decimal creditBalance;
    await using(var cr=await clientCheck.ExecuteReaderAsync(ct)){if(!await cr.ReadAsync(ct))return Results.NotFound();loyaltyPoints=cr.GetInt32(0);creditBalance=cr.GetDecimal(1);}
    return Results.Ok(new ClientSummaryDto(count,total,paid,balance,loyaltyPoints,creditBalance));
});

app.MapGet("/api/clients/{id:guid}/debts",async(Guid id,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    if(sessions.GetSession(context)is null)return Results.Unauthorized();await using var connection=await database.OpenAsync(ct);
    const string sql="SELECT t.id,t.ticket_number,CONCAT(c.first_name,' ',c.last_name),GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount) total,COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)+t.credit_used paid,GREATEST(0, GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount)-t.credit_used-COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)) balance FROM tickets t JOIN clients c ON c.id=t.client_id LEFT JOIN ticket_items i ON i.ticket_id=t.id WHERE t.client_id=@client GROUP BY t.id,t.ticket_number,c.first_name,c.last_name,t.is_express,t.express_surcharge,t.discount_amount,t.credit_used HAVING balance>0 ORDER BY MIN(t.created_at)";
    await using var command=new MySqlCommand(sql,connection);command.Parameters.AddWithValue("@client",id.ToString());await using var reader=await command.ExecuteReaderAsync(ct);var debts=new List<DebtDto>();while(await reader.ReadAsync(ct))debts.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2),reader.GetDecimal(3),reader.GetDecimal(4),reader.GetDecimal(5)));return Results.Ok(debts);
});

app.MapGet("/api/tickets",async(string? q,string? status,DateTime? from,DateTime? to,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    if(sessions.GetSession(context)is null)return Results.Unauthorized();await using var connection=await database.OpenAsync(ct);
    const string sql="SELECT t.id,t.ticket_number,c.first_name,c.last_name,t.created_at,GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount) total,COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)+t.credit_used paid,COALESCE(SUM(i.quantity),0) item_count,GROUP_CONCAT(DISTINCT i.status ORDER BY i.status SEPARATOR ', ') statuses,MIN(i.expected_pickup_at) pickup,t.notes FROM tickets t JOIN clients c ON c.id=t.client_id LEFT JOIN ticket_items i ON i.ticket_id=t.id WHERE (@q IS NULL OR t.ticket_number LIKE CONCAT('%',@q,'%') OR c.first_name LIKE CONCAT('%',@q,'%') OR c.last_name LIKE CONCAT('%',@q,'%') OR c.phone_number LIKE CONCAT('%',@q,'%')) AND (@from IS NULL OR t.created_at>=@from) AND (@to IS NULL OR t.created_at<DATE_ADD(@to,INTERVAL 1 DAY)) GROUP BY t.id,t.ticket_number,c.first_name,c.last_name,t.created_at,t.is_express,t.express_surcharge,t.discount_amount,t.credit_used,t.notes ORDER BY t.created_at DESC LIMIT 1000";
    await using var command=new MySqlCommand(sql,connection);command.Parameters.AddWithValue("@q",string.IsNullOrWhiteSpace(q)?DBNull.Value:q.Trim());command.Parameters.AddWithValue("@from",from.HasValue?from.Value.Date:DBNull.Value);command.Parameters.AddWithValue("@to",to.HasValue?to.Value.Date:DBNull.Value);
    await using var r=await command.ExecuteReaderAsync(ct);var rows=new List<TicketListDto>();while(await r.ReadAsync(ct)){var row=new TicketListDto(r.GetGuid(0),r.GetString(1),r.GetString(2)+" "+r.GetString(3),r.GetDateTime(4),r.GetDecimal(5),r.GetDecimal(6),r.GetInt64(7),r.IsDBNull(8)?"":r.GetString(8),r.IsDBNull(9)?null:r.GetDateTime(9),r.GetString(10));if(string.IsNullOrWhiteSpace(status)||row.Statuses.Contains(status,StringComparison.OrdinalIgnoreCase))rows.Add(row);}return Results.Ok(rows);
});

app.MapGet("/api/tickets/{id:guid}/receipt",async(Guid id,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    if(sessions.GetSession(context)is null)return Results.Unauthorized();await using var connection=await database.OpenAsync(ct);
    await using var ticket=new MySqlCommand("SELECT t.ticket_number,t.created_at,t.is_express,t.express_surcharge,t.notes,t.discount_amount,t.discount_reason,t.credit_used,c.first_name,c.last_name,c.phone_number,s.business_name,s.business_address,s.business_phone,s.currency_code FROM tickets t JOIN clients c ON c.id=t.client_id JOIN pressing_settings s ON s.id=1 WHERE t.id=@id",connection);ticket.Parameters.AddWithValue("@id",id.ToString());
    string ticketNumber,notes,discountReason,clientName,clientPhone,businessName,businessAddress,businessPhone,currency;DateTime createdAt;bool isExpress;decimal surcharge,discountAmount,creditUsed;
    await using(var reader=await ticket.ExecuteReaderAsync(ct)){if(!await reader.ReadAsync(ct))return Results.NotFound();ticketNumber=reader.GetString(0);createdAt=reader.GetDateTime(1);isExpress=reader.GetBoolean(2);surcharge=reader.GetDecimal(3);notes=reader.GetString(4);discountAmount=reader.GetDecimal(5);discountReason=reader.GetString(6);creditUsed=reader.GetDecimal(7);clientName=reader.GetString(8)+" "+reader.GetString(9);clientPhone=reader.GetString(10);businessName=reader.GetString(11);businessAddress=reader.GetString(12);businessPhone=reader.GetString(13);currency=reader.GetString(14);}
    var items=new List<TicketReceiptItemDto>();await using(var command=new MySqlCommand("SELECT category,description,quantity,unit_price,expected_pickup_at,status,treatments FROM ticket_items WHERE ticket_id=@id ORDER BY deposited_at",connection)){command.Parameters.AddWithValue("@id",id.ToString());await using var reader=await command.ExecuteReaderAsync(ct);while(await reader.ReadAsync(ct))items.Add(new(reader.GetString(0),reader.GetString(1),reader.GetInt32(2),reader.GetDecimal(3),reader.GetDateTime(4),reader.GetString(5),ParseTreatments(reader.GetString(6))));}
    var payments=new List<TicketReceiptPaymentDto>();await using(var command=new MySqlCommand("SELECT amount,method,paid_at FROM payments WHERE ticket_id=@id ORDER BY paid_at",connection)){command.Parameters.AddWithValue("@id",id.ToString());await using var reader=await command.ExecuteReaderAsync(ct);while(await reader.ReadAsync(ct))payments.Add(new(reader.GetDecimal(0),reader.GetString(1),reader.GetDateTime(2)));}
    var grossTotal=items.Sum(x=>x.Quantity*x.UnitPrice)+(isExpress?surcharge:0m);var netTotal=Math.Max(0m,grossTotal-discountAmount);var paid=payments.Sum(x=>x.Amount);var balance=Math.Max(0m,netTotal-creditUsed-paid);
    return Results.Ok(new TicketReceiptDto(id,ticketNumber,createdAt,isExpress,isExpress?surcharge:0m,notes,clientName,clientPhone,businessName,businessAddress,businessPhone,currency,items,payments,netTotal,paid,balance,discountAmount,discountReason,creditUsed));
});

app.MapPost("/api/tickets", async (CreateTicketInput input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    var user = sessions.GetSession(context);
    if (user is null) return Results.Unauthorized();
    if (input.ClientId == Guid.Empty || input.Items is null || input.Items.Count is < 1 or > 30)
        return Results.BadRequest(new { message = "Sélectionne un client et ajoute entre 1 et 30 articles." });
    if (input.Items.Any(item => string.IsNullOrWhiteSpace(item.Category) || item.UnitPrice < 0 || item.Quantity < 1 || item.Quantity > 200 || item.ExpectedPickupAt == default || (item.PhotoHash is not null && !ValidPhotoHash(item.PhotoHash)) || !ValidTreatments(item.Treatments)) || input.Items.Sum(item => item.Quantity) > 200)
        return Results.BadRequest(new { message = "Vérifie la catégorie, le prix, la date prévue et les photos des articles." });
    if (input.ExpressSurcharge < 0 || input.DiscountAmount < 0 || input.CreditUsed < 0 || input.AmountPaid < 0)
        return Results.BadRequest(new { message = "Les montants (remise, avoir, acompte) ne peuvent pas être négatifs." });

    var orderItems=input.Items.GroupBy(item=>(Category:item.Category.Trim().ToUpperInvariant(),Description:(item.Description??"").Trim().ToUpperInvariant(),item.UnitPrice,Pickup:item.ExpectedPickupAt.Date,Photo:(item.PhotoHash??"").ToUpperInvariant(),PhotoPath:item.PhotoPath??"",Treatments:string.Join("|",NormalizeTreatments(item.Treatments))))
        .Select(group=>group.First() with { Quantity=group.Sum(item=>item.Quantity) }).ToList();
    var grossTotal = orderItems.Sum(item => item.UnitPrice * item.Quantity) + (input.IsExpress ? input.ExpressSurcharge : 0m);
    if (input.DiscountAmount > grossTotal)
        return Results.BadRequest(new { message = "La remise ne peut pas dépasser le total brut du ticket." });
    var total = Math.Max(0m, grossTotal - input.DiscountAmount);
    var dueAfterCredit = Math.Max(0m, total - input.CreditUsed);
    if (input.AmountPaid > dueAfterCredit)
        return Results.BadRequest(new { message = "L’acompte dépasse le solde restant après remise et avoir." });

    var paymentMethod = new[] { "Cash", "MobileMoney", "BankTransfer", "Other" }.Contains(input.PaymentMethod) ? input.PaymentMethod : "Cash";
    var ticketId = Guid.NewGuid();
    var ticketNumber = "TK-" + DateTime.Now.ToString("yyyyMMdd") + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    var itemIds = new List<Guid>();
    await using var connection = await database.OpenAsync(ct);
    await using var transaction = await connection.BeginTransactionAsync(ct);
    try
    {
        await using (var lockClient = new MySqlCommand("SELECT credit_balance FROM clients WHERE id=@cid FOR UPDATE", connection, transaction))
        {
            lockClient.Parameters.AddWithValue("@cid", input.ClientId.ToString());
            var val = await lockClient.ExecuteScalarAsync(ct);
            if (val is null) { await transaction.RollbackAsync(ct); return Results.NotFound(new { message = "Client introuvable." }); }
            var availableCredit = Convert.ToDecimal(val);
            if (input.CreditUsed > availableCredit)
            {
                await transaction.RollbackAsync(ct);
                return Results.BadRequest(new { message = $"Avoir insuffisant ({availableCredit:N0} FCFA disponibles)." });
            }
        }

        await using (var ticket = new MySqlCommand("INSERT INTO tickets(id,ticket_number,client_id,created_by,is_express,express_surcharge,discount_amount,discount_reason,credit_used,notes) VALUES(@id,@number,@client,@user,@express,@surcharge,@discount,@discountReason,@creditUsed,@notes)", connection, transaction))
        {
            ticket.Parameters.AddWithValue("@id", ticketId.ToString()); ticket.Parameters.AddWithValue("@number", ticketNumber);
            ticket.Parameters.AddWithValue("@client", input.ClientId.ToString()); ticket.Parameters.AddWithValue("@user", user.Id.ToString());
            ticket.Parameters.AddWithValue("@express", input.IsExpress); ticket.Parameters.AddWithValue("@surcharge", input.IsExpress ? input.ExpressSurcharge : 0m);
            ticket.Parameters.AddWithValue("@discount", input.DiscountAmount);
            ticket.Parameters.AddWithValue("@discountReason", input.DiscountReason?.Trim() ?? "");
            ticket.Parameters.AddWithValue("@creditUsed", input.CreditUsed);
            ticket.Parameters.AddWithValue("@notes", input.Notes?.Trim() ?? "");
            await ticket.ExecuteNonQueryAsync(ct);
        }
        foreach (var item in orderItems)
        {
            var itemId = Guid.NewGuid();
            itemIds.Add(itemId);
            var safePhotoPath = string.IsNullOrWhiteSpace(item.PhotoPath) ? null : Path.GetFileName(item.PhotoPath.Trim());
            await using var insertItem = new MySqlCommand("INSERT INTO ticket_items(id,ticket_id,category,description,quantity,photo_hash,photo_path,unit_price,expected_pickup_at,status,treatments) VALUES(@id,@ticket,@category,@description,@quantity,@photo,@photoPath,@price,@pickup,'Deposited',@treatments)", connection, transaction);
            insertItem.Parameters.AddWithValue("@id", itemId.ToString()); insertItem.Parameters.AddWithValue("@ticket", ticketId.ToString());
            insertItem.Parameters.AddWithValue("@category", item.Category.Trim()); insertItem.Parameters.AddWithValue("@description", item.Description?.Trim() ?? ""); insertItem.Parameters.AddWithValue("@quantity",item.Quantity);
            insertItem.Parameters.AddWithValue("@photo", (object?)item.PhotoHash?.ToUpperInvariant() ?? DBNull.Value);
            insertItem.Parameters.AddWithValue("@photoPath", (object?)safePhotoPath ?? DBNull.Value);
            insertItem.Parameters.AddWithValue("@price", item.UnitPrice);
            insertItem.Parameters.AddWithValue("@pickup", item.ExpectedPickupAt.Date); insertItem.Parameters.AddWithValue("@treatments",JsonSerializer.Serialize(NormalizeTreatments(item.Treatments)));
            await insertItem.ExecuteNonQueryAsync(ct);
            await using var history = new MySqlCommand("INSERT INTO operation_history(ticket_id,item_id,user_id,operation_type,details) VALUES(@ticket,@item,@user,'Deposit',JSON_OBJECT('category',@category,'description',@description,'quantity',@quantity))", connection, transaction);
            history.Parameters.AddWithValue("@ticket", ticketId.ToString()); history.Parameters.AddWithValue("@item", itemId.ToString()); history.Parameters.AddWithValue("@user", user.Id.ToString());
            history.Parameters.AddWithValue("@category", item.Category.Trim()); history.Parameters.AddWithValue("@description", item.Description?.Trim() ?? "");history.Parameters.AddWithValue("@quantity",item.Quantity);
            await history.ExecuteNonQueryAsync(ct);
        }
        if (input.AmountPaid > 0)
        {
            await using var payment = new MySqlCommand("INSERT INTO payments(id,ticket_id,amount,method,created_by) VALUES(@id,@ticket,@amount,@method,@user)", connection, transaction);
            payment.Parameters.AddWithValue("@id", Guid.NewGuid().ToString()); payment.Parameters.AddWithValue("@ticket", ticketId.ToString());
            payment.Parameters.AddWithValue("@amount", input.AmountPaid); payment.Parameters.AddWithValue("@method", paymentMethod); payment.Parameters.AddWithValue("@user", user.Id.ToString());
            await payment.ExecuteNonQueryAsync(ct);
            await using var history = new MySqlCommand("INSERT INTO operation_history(ticket_id,user_id,operation_type,details) VALUES(@ticket,@user,'Payment',JSON_OBJECT('amount',@amount,'method',@method))", connection, transaction);
            history.Parameters.AddWithValue("@ticket", ticketId.ToString()); history.Parameters.AddWithValue("@user", user.Id.ToString());
            history.Parameters.AddWithValue("@amount", input.AmountPaid); history.Parameters.AddWithValue("@method", paymentMethod);
            await history.ExecuteNonQueryAsync(ct);
        }

        var earnedPoints = ItemMediaAndLoyaltyEndpoints.ComputeEarnedLoyaltyPoints(input.AmountPaid);
        if (input.CreditUsed > 0 || earnedPoints > 0)
        {
            await using var updClient = new MySqlCommand(
                "UPDATE clients SET credit_balance=GREATEST(0,credit_balance-@creditUsed), loyalty_points=loyalty_points+@pts WHERE id=@cid",
                connection, transaction);
            updClient.Parameters.AddWithValue("@creditUsed", input.CreditUsed);
            updClient.Parameters.AddWithValue("@pts", earnedPoints);
            updClient.Parameters.AddWithValue("@cid", input.ClientId.ToString());
            await updClient.ExecuteNonQueryAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return Results.Created("/api/tickets/" + ticketId, new { ticketId, ticketNumber, itemIds, total });
    }
    catch
    {
        await transaction.RollbackAsync(ct);
        throw;
    }
});

app.MapGet("/api/items", async (HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    await using var connection = await database.OpenAsync(ct);
    const string sql = "SELECT MIN(i.id),i.ticket_id,t.ticket_number,c.first_name,c.last_name,i.category,i.description,SUM(i.quantity),i.unit_price,i.expected_pickup_at,i.status,(MAX(i.photo_hash) IS NOT NULL OR MAX(i.photo_path) IS NOT NULL),c.phone_number,c.whatsapp_number,c.email,MAX(i.treatments) FROM ticket_items i JOIN tickets t ON t.id=i.ticket_id JOIN clients c ON c.id=t.client_id GROUP BY i.ticket_id,t.ticket_number,c.first_name,c.last_name,i.category,i.description,i.unit_price,i.expected_pickup_at,i.status,COALESCE(i.photo_hash,''),COALESCE(i.photo_path,''),i.treatments ORDER BY MAX(i.deposited_at) DESC LIMIT 2000";
    await using var command = new MySqlCommand(sql, connection);
    await using var reader = await command.ExecuteReaderAsync(ct);
    var rows = new List<ItemStatusDto>();
    while (await reader.ReadAsync(ct)) rows.Add(new(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3) + " " + reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetInt32(7), reader.GetDecimal(8), reader.GetDateTime(9), reader.GetString(10), reader.GetBoolean(11), reader.GetString(12), reader.IsDBNull(13)?null:reader.GetString(13),reader.IsDBNull(14)?null:reader.GetString(14),ParseTreatments(reader.GetString(15))));
    return Results.Ok(rows);
});

app.MapPut("/api/items/{id:guid}/status", async (Guid id, UpdateItemStatusInput input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, EmailNotificationService emailService, CancellationToken ct) =>
{
    var user = sessions.GetSession(context);
    if (user is null) return Results.Unauthorized();
    if (!new[] { "Deposited", "InProgress", "Ready", "PickedUp" }.Contains(input.Status)) return Results.BadRequest(new { message = "Statut d’article invalide." });
    await using var connection = await database.OpenAsync(ct);
    await using var transaction = await connection.BeginTransactionAsync(ct);
    await using var readStatus = new MySqlCommand("SELECT status,ticket_id,category,description,unit_price,expected_pickup_at,photo_hash,treatments FROM ticket_items WHERE id=@id FOR UPDATE", connection, transaction);
    readStatus.Parameters.AddWithValue("@id", id.ToString());
    await using var reader = await readStatus.ExecuteReaderAsync(ct);
    if (!await reader.ReadAsync(ct)) { await transaction.RollbackAsync(ct); return Results.NotFound(); }
    var oldStatus = reader.GetString(0); var ticketId = reader.GetGuid(1); var category=reader.GetString(2);var description=reader.GetString(3);var unitPrice=reader.GetDecimal(4);var pickup=reader.GetDateTime(5);var photo=reader.IsDBNull(6)?null:reader.GetString(6);var treatments=reader.GetString(7);await reader.CloseAsync();
    if (oldStatus == input.Status) { await transaction.CommitAsync(ct); return Results.Ok(new { ticketReady = false, autoEmailSent = false, autoEmailInfo = (string?)null }); }
    await using var matching=new MySqlCommand("SELECT id FROM ticket_items WHERE ticket_id=@ticket AND category=@category AND description=@description AND unit_price=@price AND expected_pickup_at=@pickup AND status=@old AND photo_hash <=> @photo AND treatments=@treatments FOR UPDATE",connection,transaction);
    matching.Parameters.AddWithValue("@ticket",ticketId.ToString());matching.Parameters.AddWithValue("@category",category);matching.Parameters.AddWithValue("@description",description);matching.Parameters.AddWithValue("@price",unitPrice);matching.Parameters.AddWithValue("@pickup",pickup);matching.Parameters.AddWithValue("@old",oldStatus);matching.Parameters.AddWithValue("@photo",(object?)photo??DBNull.Value);matching.Parameters.AddWithValue("@treatments",treatments);
    var matchingIds=new List<Guid>();await using(var matchingReader=await matching.ExecuteReaderAsync(ct)){while(await matchingReader.ReadAsync(ct))matchingIds.Add(matchingReader.GetGuid(0));}
    await using var update = new MySqlCommand("UPDATE ticket_items SET status=@status,picked_up_at=IF(@status='PickedUp',NOW(6),NULL) WHERE ticket_id=@ticket AND category=@category AND description=@description AND unit_price=@price AND expected_pickup_at=@pickup AND status=@old AND photo_hash <=> @photo AND treatments=@treatments", connection, transaction);
    update.Parameters.AddWithValue("@status", input.Status);update.Parameters.AddWithValue("@ticket",ticketId.ToString());update.Parameters.AddWithValue("@category",category);update.Parameters.AddWithValue("@description",description);update.Parameters.AddWithValue("@price",unitPrice);update.Parameters.AddWithValue("@pickup",pickup);update.Parameters.AddWithValue("@old",oldStatus);update.Parameters.AddWithValue("@photo",(object?)photo??DBNull.Value);update.Parameters.AddWithValue("@treatments",treatments);await update.ExecuteNonQueryAsync(ct);
    foreach(var itemId in matchingIds){await using var history = new MySqlCommand("INSERT INTO operation_history(ticket_id,item_id,user_id,operation_type,details) VALUES(@ticket,@item,@user,'StatusChanged',JSON_OBJECT('from',@from,'to',@to))", connection, transaction);history.Parameters.AddWithValue("@ticket", ticketId.ToString()); history.Parameters.AddWithValue("@item", itemId.ToString()); history.Parameters.AddWithValue("@user", user.Id.ToString());history.Parameters.AddWithValue("@from", oldStatus); history.Parameters.AddWithValue("@to", input.Status); await history.ExecuteNonQueryAsync(ct);}
    await transaction.CommitAsync(ct);
    if (input.Status == "Ready")
    {
        var notify = await PickupOrderEndpoints.TryAutoNotifyReadyAsync(ticketId, connection, emailService, ct);
        return Results.Ok(new { ticketReady = notify.TicketReady, autoEmailSent = notify.AutoEmailSent, autoEmailInfo = notify.AutoEmailInfo });
    }
    return Results.Ok(new { ticketReady = false, autoEmailSent = false, autoEmailInfo = (string?)null });
});

app.MapPut("/api/tickets/{id:guid}/mark-ready", async (Guid id, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, EmailNotificationService emailService, CancellationToken ct) =>
{
    var user = sessions.GetSession(context);
    if (user is null) return Results.Unauthorized();
    await using var connection = await database.OpenAsync(ct);
    await using var transaction = await connection.BeginTransactionAsync(ct);
    var toUpdate = new List<(Guid ItemId, string OldStatus)>();
    await using (var cmd = new MySqlCommand("SELECT id,status FROM ticket_items WHERE ticket_id=@ticket AND status IN ('Deposited','InProgress') FOR UPDATE", connection, transaction))
    {
        cmd.Parameters.AddWithValue("@ticket", id.ToString());
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) toUpdate.Add((reader.GetGuid(0), reader.GetString(1)));
    }
    if (toUpdate.Count > 0)
    {
        await using var upd = new MySqlCommand("UPDATE ticket_items SET status='Ready' WHERE ticket_id=@ticket AND status IN ('Deposited','InProgress')", connection, transaction);
        upd.Parameters.AddWithValue("@ticket", id.ToString());
        await upd.ExecuteNonQueryAsync(ct);
        foreach (var (itemId, oldStatus) in toUpdate)
        {
            await using var history = new MySqlCommand("INSERT INTO operation_history(ticket_id,item_id,user_id,operation_type,details) VALUES(@ticket,@item,@user,'StatusChanged',JSON_OBJECT('from',@from,'to','Ready'))", connection, transaction);
            history.Parameters.AddWithValue("@ticket", id.ToString());
            history.Parameters.AddWithValue("@item", itemId.ToString());
            history.Parameters.AddWithValue("@user", user.Id.ToString());
            history.Parameters.AddWithValue("@from", oldStatus);
            await history.ExecuteNonQueryAsync(ct);
        }
    }
    await transaction.CommitAsync(ct);
    var notify = await PickupOrderEndpoints.TryAutoNotifyReadyAsync(id, connection, emailService, ct);
    return Results.Ok(new { updatedCount = toUpdate.Count, ticketReady = notify.TicketReady, autoEmailSent = notify.AutoEmailSent, autoEmailInfo = notify.AutoEmailInfo });
});

app.MapPost("/api/items/search-by-photo", async (PhotoSearchInput input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    if (!ValidPhotoHash(input.Hash)) return Results.BadRequest(new { message = "Image invalide. Sélectionne une image JPG, PNG ou BMP." });
    await using var connection = await database.OpenAsync(ct);
    const string sql = "SELECT MIN(i.id),t.ticket_number,c.first_name,c.last_name,i.category,i.description,i.status,i.expected_pickup_at,BIT_COUNT(CAST(CONV(i.photo_hash,16,10) AS UNSIGNED) ^ CAST(CONV(@hash,16,10) AS UNSIGNED)) AS distance,SUM(i.quantity),MAX(i.treatments) FROM ticket_items i JOIN tickets t ON t.id=i.ticket_id JOIN clients c ON c.id=t.client_id WHERE i.photo_hash IS NOT NULL GROUP BY i.ticket_id,t.ticket_number,c.first_name,c.last_name,i.category,i.description,i.status,i.expected_pickup_at,i.photo_hash,i.treatments HAVING distance<=18 ORDER BY distance LIMIT 20";
    await using var command = new MySqlCommand(sql, connection); command.Parameters.AddWithValue("@hash", input.Hash.ToUpperInvariant());
    await using var reader = await command.ExecuteReaderAsync(ct);
    var rows = new List<PhotoSearchResult>();
    while (await reader.ReadAsync(ct)) rows.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2) + " " + reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetDateTime(7), reader.GetInt32(8),reader.GetInt32(9),ParseTreatments(reader.GetString(10))));
    return Results.Ok(rows);
});

app.MapGet("/api/history", async (DateTime? from, DateTime? to, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    if (sessions.GetSession(context) is null) return Results.Unauthorized();
    await using var connection = await database.OpenAsync(ct);
    const string sql = "SELECT h.id,h.occurred_at,h.operation_type,h.details,t.ticket_number,c.first_name,c.last_name,u.full_name FROM operation_history h LEFT JOIN tickets t ON t.id=h.ticket_id LEFT JOIN clients c ON c.id=t.client_id JOIN app_users u ON u.id=h.user_id WHERE (@from IS NULL OR h.occurred_at>=@from) AND (@to IS NULL OR h.occurred_at<DATE_ADD(@to,INTERVAL 1 DAY)) ORDER BY h.occurred_at DESC LIMIT 2000";
    await using var command = new MySqlCommand(sql, connection);
    command.Parameters.AddWithValue("@from", from?.Date is { } f ? f : DBNull.Value); command.Parameters.AddWithValue("@to", to?.Date is { } d ? d : DBNull.Value);
    await using var reader = await command.ExecuteReaderAsync(ct); var rows = new List<HistoryDto>();
    while (await reader.ReadAsync(ct)) rows.Add(new(reader.GetInt64(0), reader.GetDateTime(1), reader.GetString(2), reader.IsDBNull(3) ? "" : reader.GetString(3), reader.IsDBNull(4) ? "" : reader.GetString(4), reader.IsDBNull(5) ? "" : reader.GetString(5) + " " + reader.GetString(6), reader.GetString(7)));
    return Results.Ok(rows);
});

app.MapGet("/api/finance", async (DateTime? date, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    var user = sessions.GetSession(context); if (user is null) return Results.Unauthorized(); if (!user.IsAdmin) return Results.StatusCode(403);
    var day = (date ?? DateTime.Today).Date; await using var connection = await database.OpenAsync(ct);
    await using var totals = new MySqlCommand("SELECT COALESCE(SUM(amount),0) FROM payments WHERE paid_at>=@day AND paid_at<DATE_ADD(@day,INTERVAL 1 DAY)", connection); totals.Parameters.AddWithValue("@day", day);
    var collected = Convert.ToDecimal(await totals.ExecuteScalarAsync(ct));
    await using var expenseTotalCommand = new MySqlCommand("SELECT COALESCE(SUM(amount),0) FROM cash_expenses WHERE spent_at>=@day AND spent_at<DATE_ADD(@day,INTERVAL 1 DAY)", connection); expenseTotalCommand.Parameters.AddWithValue("@day", day);
    var expensesToday = Convert.ToDecimal(await expenseTotalCommand.ExecuteScalarAsync(ct));
    await using var expensesCommand = new MySqlCommand("SELECT id,category,description,amount,spent_at FROM cash_expenses WHERE spent_at>=@day AND spent_at<DATE_ADD(@day,INTERVAL 1 DAY) ORDER BY spent_at DESC", connection); expensesCommand.Parameters.AddWithValue("@day", day);
    await using var expensesReader = await expensesCommand.ExecuteReaderAsync(ct); var expenses = new List<ExpenseDto>(); while(await expensesReader.ReadAsync(ct)) expenses.Add(new(expensesReader.GetGuid(0),expensesReader.GetString(1),expensesReader.GetString(2),expensesReader.GetDecimal(3),expensesReader.GetDateTime(4)));
    await expensesReader.CloseAsync();
    const string sql = "SELECT t.id,t.ticket_number,c.first_name,c.last_name,GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount) AS total,COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)+t.credit_used AS paid FROM tickets t JOIN clients c ON c.id=t.client_id JOIN ticket_items i ON i.ticket_id=t.id GROUP BY t.id,t.ticket_number,c.first_name,c.last_name,t.express_surcharge,t.is_express,t.discount_amount,t.credit_used,t.created_at HAVING total>paid ORDER BY t.created_at DESC LIMIT 1000";
    await using var command = new MySqlCommand(sql, connection); await using var reader = await command.ExecuteReaderAsync(ct); var debts = new List<DebtDto>();
    while (await reader.ReadAsync(ct)) debts.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2)+" "+reader.GetString(3), reader.GetDecimal(4), reader.GetDecimal(5), reader.GetDecimal(4)-reader.GetDecimal(5)));
    return Results.Ok(new FinanceDto(day, collected, expensesToday, collected-expensesToday, debts.Sum(x => x.Balance), debts, expenses));
});

app.MapPost("/api/expenses",async(ExpenseInput input,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(403);
    if(string.IsNullOrWhiteSpace(input.Category)||input.Category.Length>100||input.Amount<=0||input.Amount>1_000_000_000m)return Results.BadRequest(new{message="Catégorie et montant de dépense valides obligatoires."});
    await using var connection=await database.OpenAsync(ct);var id=Guid.NewGuid();await using var command=new MySqlCommand("INSERT INTO cash_expenses(id,category,description,amount,created_by) VALUES(@id,@category,@description,@amount,@user)",connection);
    command.Parameters.AddWithValue("@id",id.ToString());command.Parameters.AddWithValue("@category",input.Category.Trim());command.Parameters.AddWithValue("@description",input.Description?.Trim()??"");command.Parameters.AddWithValue("@amount",input.Amount);command.Parameters.AddWithValue("@user",user.Id.ToString());await command.ExecuteNonQueryAsync(ct);return Results.Created("/api/expenses/"+id,new{id});
});

app.MapPost("/api/tickets/{id:guid}/payments", async (Guid id, PaymentInput input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
{
    var user=sessions.GetSession(context); if(user is null) return Results.Unauthorized();
    if(input.Amount<=0 || input.Amount>1_000_000_000m) return Results.BadRequest(new {message="Saisis un montant positif valide."});
    var method=new[]{"Cash","MobileMoney","BankTransfer","Other"}.Contains(input.Method)?input.Method:"Cash";
    await using var connection=await database.OpenAsync(ct); await using var transaction=await connection.BeginTransactionAsync(ct);
    try
    {
        await using var lockTicket=new MySqlCommand("SELECT ticket_number,client_id FROM tickets WHERE id=@id FOR UPDATE",connection,transaction);lockTicket.Parameters.AddWithValue("@id",id.ToString());
        string ticketNumber; Guid clientId;
        await using(var lr=await lockTicket.ExecuteReaderAsync(ct)){if(!await lr.ReadAsync(ct)){await transaction.RollbackAsync(ct);return Results.NotFound();}ticketNumber=lr.GetString(0);clientId=lr.GetGuid(1);}
        await using var balanceCommand=new MySqlCommand("SELECT GREATEST(0, GREATEST(0, COALESCE((SELECT SUM(i.quantity*i.unit_price) FROM ticket_items i WHERE i.ticket_id=t.id),0)+CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END-t.discount_amount)-t.credit_used-COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)) FROM tickets t WHERE t.id=@id",connection,transaction);
        balanceCommand.Parameters.AddWithValue("@id",id.ToString());var balance=Convert.ToDecimal(await balanceCommand.ExecuteScalarAsync(ct));
        if(input.Amount>balance){await transaction.RollbackAsync(ct);return Results.BadRequest(new {message="Le paiement dépasse le solde restant du ticket."});}
        await using var payment=new MySqlCommand("INSERT INTO payments(id,ticket_id,amount,method,created_by) VALUES(@id,@ticket,@amount,@method,@user)",connection,transaction);
        payment.Parameters.AddWithValue("@id",Guid.NewGuid().ToString());payment.Parameters.AddWithValue("@ticket",id.ToString());payment.Parameters.AddWithValue("@amount",input.Amount);payment.Parameters.AddWithValue("@method",method);payment.Parameters.AddWithValue("@user",user.Id.ToString());await payment.ExecuteNonQueryAsync(ct);
        var pts=ItemMediaAndLoyaltyEndpoints.ComputeEarnedLoyaltyPoints(input.Amount);
        if(pts>0){await using var updPts=new MySqlCommand("UPDATE clients SET loyalty_points=loyalty_points+@pts WHERE id=@cid",connection,transaction);updPts.Parameters.AddWithValue("@pts",pts);updPts.Parameters.AddWithValue("@cid",clientId.ToString());await updPts.ExecuteNonQueryAsync(ct);}
        await using var history=new MySqlCommand("INSERT INTO operation_history(ticket_id,user_id,operation_type,details) VALUES(@ticket,@user,'Payment',JSON_OBJECT('amount',@amount,'method',@method))",connection,transaction);
        history.Parameters.AddWithValue("@ticket",id.ToString());history.Parameters.AddWithValue("@user",user.Id.ToString());history.Parameters.AddWithValue("@amount",input.Amount);history.Parameters.AddWithValue("@method",method);await history.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);return Results.Ok(new{ticketNumber,balanceRemaining=balance-input.Amount});
    }catch{await transaction.RollbackAsync(ct);throw;}
});

app.MapPost("/api/tariffs", async (TariffInput input,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(403);
    if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Length>100||input.Price<0)return Results.BadRequest(new{message="Nom et tarif valide obligatoires."});
    await using var connection=await database.OpenAsync(ct);var id=Guid.NewGuid();await using var command=new MySqlCommand("INSERT INTO pricing_categories(id,name,price,is_active,display_order) VALUES(@id,@name,@price,1,@order)",connection);
    command.Parameters.AddWithValue("@id",id.ToString());command.Parameters.AddWithValue("@name",input.Name.Trim());command.Parameters.AddWithValue("@price",input.Price);command.Parameters.AddWithValue("@order",input.DisplayOrder);try{await command.ExecuteNonQueryAsync(ct);}catch(MySqlException ex)when(ex.Number==1062){return Results.Conflict(new{message="Une catégorie porte déjà ce nom."});}return Results.Created("/api/tariffs/"+id,new{id});
});
app.MapPut("/api/tariffs/{id:guid}",async(Guid id,TariffInput input,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(403);if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Length>100||input.Price<0)return Results.BadRequest(new{message="Nom et tarif valide obligatoires."});
    await using var connection=await database.OpenAsync(ct);await using var command=new MySqlCommand("UPDATE pricing_categories SET name=@name,price=@price,display_order=@order,is_active=@active WHERE id=@id",connection);command.Parameters.AddWithValue("@name",input.Name.Trim());command.Parameters.AddWithValue("@price",input.Price);command.Parameters.AddWithValue("@order",input.DisplayOrder);command.Parameters.AddWithValue("@active",input.IsActive);command.Parameters.AddWithValue("@id",id.ToString());try{return await command.ExecuteNonQueryAsync(ct)==0?Results.NotFound():Results.NoContent();}catch(MySqlException ex)when(ex.Number==1062){return Results.Conflict(new{message="Une catégorie porte déjà ce nom."});}
});

app.MapPut("/api/pressing-settings",async(PressingSettingsInput input,HttpContext context,SessionService sessions,DatabaseConnectionFactory database,CancellationToken ct)=>
{
    var user=sessions.GetSession(context);if(user is null)return Results.Unauthorized();if(!user.IsAdmin)return Results.StatusCode(403);if(string.IsNullOrWhiteSpace(input.BusinessName)||input.ExpressSurcharge<0)return Results.BadRequest(new{message="Nom du pressing et supplément express valides obligatoires."});
    await using var connection=await database.OpenAsync(ct);await using var command=new MySqlCommand("UPDATE pressing_settings SET business_name=@name,business_address=@address,business_phone=@phone,currency_code=@currency,express_surcharge=@surcharge,express_enabled=@express,multiple_pickup_dates_enabled=@dates WHERE id=1",connection);
    command.Parameters.AddWithValue("@name",input.BusinessName.Trim());command.Parameters.AddWithValue("@address",input.BusinessAddress?.Trim()??"");command.Parameters.AddWithValue("@phone",input.BusinessPhone?.Trim()??"");command.Parameters.AddWithValue("@currency",string.IsNullOrWhiteSpace(input.CurrencyCode)?"FCFA":input.CurrencyCode.Trim());command.Parameters.AddWithValue("@surcharge",input.ExpressSurcharge);command.Parameters.AddWithValue("@express",input.ExpressEnabled);command.Parameters.AddWithValue("@dates",input.MultiplePickupDatesEnabled);await command.ExecuteNonQueryAsync(ct);return Results.NoContent();
});
app.MapPickupAndWebEndpoints();
app.MapAdvancedOperationsEndpoints();
app.MapOpenRouterAssistantEndpoints();
app.MapItemMediaAndLoyaltyEndpoints();
app.MapLicenseEndpoints();
if (string.IsNullOrWhiteSpace(configuredUrls))
    app.Run();
else
    app.Run(configuredUrls);

static string[] AllowedTreatments() => ["Lavage","Rinçage","Essorage","Séchage","Repassage","Détachage","Nettoyage à sec","Pliage","Amidonnage"];
static List<string> NormalizeTreatments(List<string>? values) { var allowed=AllowedTreatments(); return (values ?? []).Where(x => allowed.Contains(x,StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>Array.FindIndex(allowed,a=>a.Equals(x,StringComparison.OrdinalIgnoreCase))).ToList(); }
static bool ValidTreatments(List<string>? values) { var allowed=AllowedTreatments(); return values is { Count: > 0 and <= 9 } && values.All(x=>allowed.Contains(x,StringComparer.OrdinalIgnoreCase)) && values.Distinct(StringComparer.OrdinalIgnoreCase).Count()==values.Count; }
static List<string> ParseTreatments(string? json) { try { return string.IsNullOrWhiteSpace(json)?[]:JsonSerializer.Deserialize<List<string>>(json)??[]; } catch { return []; } }
static bool ValidEmail(string email) => email.Contains('@') && email.Contains('.', StringComparison.Ordinal);
static bool ValidPhotoHash(string hash) => hash.Length == 16 && hash.All(Uri.IsHexDigit);
static bool ValidClient(ClientInput input) => !string.IsNullOrWhiteSpace(input.LastName) && !string.IsNullOrWhiteSpace(input.FirstName) && !string.IsNullOrWhiteSpace(input.PhoneNumber) && (string.IsNullOrWhiteSpace(input.Email) || ValidEmail(input.Email));
static void AddClientParameters(MySqlCommand command, Guid id, ClientInput input)
{
    command.Parameters.AddWithValue("@id", id.ToString());
    command.Parameters.AddWithValue("@last", input.LastName.Trim());
    command.Parameters.AddWithValue("@first", input.FirstName.Trim());
    command.Parameters.AddWithValue("@phone", input.PhoneNumber.Trim());
    command.Parameters.AddWithValue("@whatsapp", string.IsNullOrWhiteSpace(input.WhatsAppNumber) ? DBNull.Value : input.WhatsAppNumber.Trim());
    command.Parameters.AddWithValue("@email", string.IsNullOrWhiteSpace(input.Email) ? DBNull.Value : input.Email.Trim());
}
public sealed record LoginInput(string Email, string Password);
public sealed record ChangePasswordInput(string CurrentPassword, string NewPassword);
public sealed record ResetEmployeePasswordInput(string NewPassword);
public sealed record EmailAppPasswordInput(string AppPassword);
public sealed record RegisterInput(string Email, string FullName, string Password);
public sealed record EmployeeUpdateInput(string Email,string FullName);
public sealed record EmployeeDto(Guid Id,string Email,string FullName,string Role,bool IsActive,DateTime CreatedAt);
public sealed record ClientInput(string LastName, string FirstName, string PhoneNumber, string? WhatsAppNumber, string? Email=null);
public sealed record ClientDto(Guid Id, string LastName, string FirstName, string PhoneNumber, string? WhatsAppNumber, string? Email, DateTime CreatedAt);
public sealed record TariffDto(Guid Id, string Name, decimal Price, bool IsActive, int DisplayOrder);
public sealed record CreateTicketInput(Guid ClientId, bool IsExpress, decimal ExpressSurcharge, decimal AmountPaid, string PaymentMethod, List<CreateTicketItemInput> Items, string? Notes, decimal DiscountAmount = 0m, string? DiscountReason = null, decimal CreditUsed = 0m);
public sealed record CreateTicketItemInput(string Category, string? Description, int Quantity, decimal UnitPrice, DateTime ExpectedPickupAt, string? PhotoHash, List<string>? Treatments=null, string? PhotoPath=null);
public sealed record UpdateItemStatusInput(string Status);
public sealed record PhotoSearchInput(string Hash);
public sealed record ItemStatusDto(Guid Id, Guid TicketId, string TicketNumber, string ClientName, string Category, string Description, int Quantity, decimal UnitPrice, DateTime ExpectedPickupAt, string Status, bool HasPhoto,string PhoneNumber,string? WhatsAppNumber,string? Email,List<string> Treatments);
public sealed record PhotoSearchResult(Guid ItemId, string TicketNumber, string ClientName, string Category, string Description, string Status, DateTime ExpectedPickupAt, int Distance,int Quantity,List<string> Treatments);
public sealed record HistoryDto(long Id,DateTime OccurredAt,string OperationType,string Details,string TicketNumber,string ClientName,string UserName);
public sealed record FinanceDto(DateTime Date,decimal CollectedToday,decimal ExpensesToday,decimal TheoreticalCash,decimal OutstandingTotal,List<DebtDto> Debts,List<ExpenseDto> Expenses);
public sealed record DebtDto(Guid TicketId,string TicketNumber,string ClientName,decimal Total,decimal Paid,decimal Balance);
public sealed record ExpenseDto(Guid Id,string Category,string Description,decimal Amount,DateTime SpentAt);
public sealed record ExpenseInput(string Category,string? Description,decimal Amount);
public sealed record PaymentInput(decimal Amount,string Method);
public sealed record TariffInput(string Name,decimal Price,int DisplayOrder,bool IsActive=true);
public sealed record PressingSettingsInput(string BusinessName,string? BusinessAddress,string? BusinessPhone,string CurrencyCode,decimal ExpressSurcharge,bool ExpressEnabled,bool MultiplePickupDatesEnabled);


public sealed record PressingSettingsDto(string BusinessName,string BusinessAddress,string BusinessPhone,string CurrencyCode,decimal ExpressSurcharge,bool ExpressEnabled,bool MultiplePickupDatesEnabled);
public sealed record DashboardDto(long Clients,long TicketsToday,long ProcessingItems,long ReadyItems,long OverdueItems,decimal? CollectedToday,decimal? OutstandingTotal,bool IsAdmin);
public sealed record AssistantInsightDto(string Category,string Title,string Details,string Priority);
public sealed record ClientSummaryDto(long TicketCount,decimal TotalBilled,decimal TotalPaid,decimal Balance,int LoyaltyPoints=0,decimal CreditBalance=0m);
public sealed record TicketListDto(Guid Id,string TicketNumber,string ClientName,DateTime CreatedAt,decimal Total,decimal Paid,long ItemCount,string Statuses,DateTime? ExpectedPickupAt,string Notes);
public sealed record TicketReceiptDto(Guid TicketId,string TicketNumber,DateTime CreatedAt,bool IsExpress,decimal ExpressSurcharge,string Notes,string ClientName,string ClientPhone,string BusinessName,string BusinessAddress,string BusinessPhone,string CurrencyCode,List<TicketReceiptItemDto> Items,List<TicketReceiptPaymentDto> Payments,decimal Total,decimal Paid,decimal Balance,decimal DiscountAmount=0m,string DiscountReason="",decimal CreditUsed=0m);
public sealed record TicketReceiptItemDto(string Category,string Description,int Quantity,decimal UnitPrice,DateTime ExpectedPickupAt,string Status,List<string> Treatments);
public sealed record TicketReceiptPaymentDto(decimal Amount,string Method,DateTime PaidAt);

