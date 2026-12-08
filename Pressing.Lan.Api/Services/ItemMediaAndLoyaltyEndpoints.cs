using MySqlConnector;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Endpoints pour les photos d'articles, la fidélité client et les informations HTTPS/certificat LAN.
/// </summary>
public static class ItemMediaAndLoyaltyEndpoints
{
    public const int PointsPerThousandCurrency = 1;
    public const int PointsToRedeemUnit = 100;
    public const decimal CreditPerRedeemUnit = 1000m;
    private const int DefaultHttpsPort = 5443;
    private const int DefaultHttpPort = 5071;

    private static string PhotosDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PressingPro",
        "Photos");

    public static void MapItemMediaAndLoyaltyEndpoints(this WebApplication app)
    {
        app.MapGet("/api/public/https-info", (LanCertificateService certs) =>
        {
            var ips = LanCertificateService.GetLocalIPv4Addresses().Select(x => x.ToString()).ToList();
            return Results.Ok(new
            {
                httpsPort = DefaultHttpsPort,
                httpPort = DefaultHttpPort,
                thumbprint = certs.GetThumbprint(),
                urls = ips.Select(ip => $"https://{ip}:{DefaultHttpsPort}").Prepend($"https://127.0.0.1:{DefaultHttpsPort}").ToList()
            });
        });

        app.MapGet("/api/public/certificate", (LanCertificateService certs) =>
        {
            var bytes = certs.GetPublicCertificateBytes();
            return Results.File(bytes, "application/x-x509-ca-cert", "keyce-pressing-lan.cer");
        });

        app.MapPost("/api/items/photos", async (PhotoUploadInput input, HttpContext context, SessionService sessions, CancellationToken ct) =>
        {
            if (sessions.GetSession(context) is null) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(input.ContentBase64))
                return Results.BadRequest(new { message = "Aucune donnée image reçue." });

            byte[] bytes;
            try { bytes = Convert.FromBase64String(input.ContentBase64); }
            catch (FormatException) { return Results.BadRequest(new { message = "Format d'image Base64 invalide." }); }

            if (bytes.Length is < 16 or > 5 * 1024 * 1024)
                return Results.BadRequest(new { message = "L'image doit faire au maximum 5 Mo." });

            var ext = DetectImageExtension(bytes);
            if (ext is null)
                return Results.BadRequest(new { message = "Format non supporté. Utilise JPG, PNG ou BMP." });

            Directory.CreateDirectory(PhotosDirectory);
            var safeName = Guid.NewGuid().ToString("N") + ext;
            var fullPath = Path.Combine(PhotosDirectory, safeName);
            await File.WriteAllBytesAsync(fullPath, bytes, ct);

            return Results.Ok(new { photoPath = safeName, sizeBytes = bytes.Length });
        });

        app.MapGet("/api/items/{id:guid}/photo", async (Guid id, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            if (sessions.GetSession(context) is null) return Results.Unauthorized();
            await using var connection = await database.OpenAsync(ct);

            await using var cmd = new MySqlCommand("""
                SELECT i.photo_path,
                       (SELECT s.photo_path FROM ticket_items s
                        WHERE s.ticket_id=i.ticket_id AND s.category=i.category
                          AND s.description=i.description AND s.photo_path IS NOT NULL
                        LIMIT 1)
                FROM ticket_items i WHERE i.id=@id
                """, connection);
            cmd.Parameters.AddWithValue("@id", id.ToString());

            string? photoPath = null;
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await reader.ReadAsync(ct)) return Results.NotFound(new { message = "Article introuvable." });
                photoPath = !reader.IsDBNull(0) ? reader.GetString(0) : (!reader.IsDBNull(1) ? reader.GetString(1) : null);
            }

            if (string.IsNullOrWhiteSpace(photoPath))
                return Results.NotFound(new { message = "Aucune photo stockée sur le serveur pour cet article." });

            var safeFileName = Path.GetFileName(photoPath);
            var fullPath = Path.Combine(PhotosDirectory, safeFileName);
            if (!File.Exists(fullPath))
                return Results.NotFound(new { message = "Le fichier photo est introuvable sur le serveur." });

            var contentType = Path.GetExtension(safeFileName).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".bmp" => "image/bmp",
                _ => "image/jpeg"
            };
            return Results.File(fullPath, contentType);
        });

        app.MapPost("/api/clients/{id:guid}/credits", async (Guid id, ClientCreditInput input, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();

            await using var connection = await database.OpenAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            try
            {
                await using var loadCmd = new MySqlCommand("SELECT loyalty_points, credit_balance FROM clients WHERE id=@id FOR UPDATE", connection, transaction);
                loadCmd.Parameters.AddWithValue("@id", id.ToString());
                int currentPoints;
                decimal currentCredit;
                await using (var r = await loadCmd.ExecuteReaderAsync(ct))
                {
                    if (!await r.ReadAsync(ct)) { await transaction.RollbackAsync(ct); return Results.NotFound(); }
                    currentPoints = r.GetInt32(0);
                    currentCredit = r.GetDecimal(1);
                }

                decimal creditDelta = 0m;
                int pointsDelta = 0;

                if (string.Equals(input.Action, "RedeemPoints", StringComparison.OrdinalIgnoreCase))
                {
                    var units = input.PointsToRedeem / PointsToRedeemUnit;
                    if (units < 1)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.BadRequest(new { message = $"Il faut au moins {PointsToRedeemUnit} points pour convertir en avoir." });
                    }
                    var usedPoints = units * PointsToRedeemUnit;
                    if (usedPoints > currentPoints)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.BadRequest(new { message = $"Points insuffisants ({currentPoints} pts disponibles)." });
                    }
                    pointsDelta = -usedPoints;
                    creditDelta = units * CreditPerRedeemUnit;
                }
                else
                {
                    if (!user.IsAdmin)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.StatusCode(403);
                    }
                    if (input.Amount <= 0 || input.Amount > 10_000_000m)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.BadRequest(new { message = "Saisis un montant d'avoir positif valide." });
                    }
                    creditDelta = input.Amount;
                }

                await using var upd = new MySqlCommand(
                    "UPDATE clients SET loyalty_points=loyalty_points+@pts, credit_balance=credit_balance+@cred WHERE id=@id",
                    connection, transaction);
                upd.Parameters.AddWithValue("@pts", pointsDelta);
                upd.Parameters.AddWithValue("@cred", creditDelta);
                upd.Parameters.AddWithValue("@id", id.ToString());
                await upd.ExecuteNonQueryAsync(ct);

                await using var hist = new MySqlCommand(
                    "INSERT INTO operation_history(user_id,operation_type,details) VALUES(@user,'ClientCredit',JSON_OBJECT('clientId',@cid,'creditDelta',@cred,'pointsDelta',@pts,'reason',@reason))",
                    connection, transaction);
                hist.Parameters.AddWithValue("@user", user.Id.ToString());
                hist.Parameters.AddWithValue("@cid", id.ToString());
                hist.Parameters.AddWithValue("@cred", creditDelta);
                hist.Parameters.AddWithValue("@pts", pointsDelta);
                hist.Parameters.AddWithValue("@reason", input.Reason?.Trim() ?? input.Action);
                await hist.ExecuteNonQueryAsync(ct);

                await transaction.CommitAsync(ct);
                return Results.Ok(new
                {
                    loyaltyPoints = currentPoints + pointsDelta,
                    creditBalance = currentCredit + creditDelta
                });
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }
        });
    }

    internal static string? DetectImageExtension(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return ".png";
        if (bytes.Length >= 2 && bytes[0] == 0x42 && bytes[1] == 0x4D) return ".bmp";
        return null;
    }

    internal static int ComputeEarnedLoyaltyPoints(decimal paidAmount) =>
        paidAmount <= 0m ? 0 : (int)Math.Floor(paidAmount / 1000m) * PointsPerThousandCurrency;
}

public sealed record PhotoUploadInput(string? FileName, string ContentBase64);
public sealed record ClientCreditInput(string Action, decimal Amount = 0m, int PointsToRedeem = 0, string? Reason = null);
