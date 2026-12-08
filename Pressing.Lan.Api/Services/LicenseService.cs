using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Win32;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Vérifie la licence logicielle signée (ECDSA) et liée à l'empreinte de la machine.
/// </summary>
public sealed class LicenseService(IDataProtectionProvider protectionProvider)
{
    public const string EmbeddedPublicKeySpkiBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEgrpoPjWO9BVDdoBD6UcfvHWHm6ghX2h9teO8x0oHWR4SZy8vaG9VEjBYAUUjaFjS0j0fzg2/bSEgeVDFPIIpzA==";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDataProtector _protector = protectionProvider.CreateProtector("PressingPro.LicenseKey.v1");
    private readonly string _licenseFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PressingPro",
        "license.bin");
    private readonly Lock _cacheLock = new();
    private string? _cachedRawToken;
    private LicenseStatusDto? _cachedStatus;

    public string MachineId { get; } = ComputeMachineFingerprint();

    public LicenseStatusDto GetStatus()
    {
        lock (_cacheLock)
        {
            if (_cachedStatus is not null)
            {
                if (_cachedStatus.IsValid && _cachedStatus.ExpiresAt.HasValue && DateTime.Today > _cachedStatus.ExpiresAt.Value.Date)
                {
                    _cachedStatus = ValidateToken(_cachedRawToken, MachineId, DateTime.Today);
                }
                return _cachedStatus;
            }

            string? token = null;
            if (File.Exists(_licenseFile))
            {
                try
                {
                    token = _protector.Unprotect(File.ReadAllText(_licenseFile, Encoding.UTF8)).Trim();
                }
                catch
                {
                    _cachedStatus = new LicenseStatusDto(
                        false,
                        "Corrupted",
                        MachineId,
                        null,
                        null,
                        null,
                        null,
                        null,
                        null,
                        "Le fichier de licence stocké sur ce poste serveur est illisible. Réactivez votre clé de licence.");
                    return _cachedStatus;
                }
            }

            _cachedRawToken = token;
            _cachedStatus = ValidateToken(token, MachineId, DateTime.Today);
            return _cachedStatus;
        }
    }

    public async Task<LicenseStatusDto> ActivateAsync(string? licenseKey, CancellationToken ct)
    {
        var cleaned = NormalizeTokenInput(licenseKey);
        var status = ValidateToken(cleaned, MachineId, DateTime.Today);
        if (!status.IsValid)
            throw new InvalidOperationException(status.Message);

        var dir = Path.GetDirectoryName(_licenseFile)!;
        Directory.CreateDirectory(dir);
        var protectedPayload = _protector.Protect(cleaned);
        var tmp = _licenseFile + ".tmp";
        await File.WriteAllTextAsync(tmp, protectedPayload, Encoding.UTF8, ct);
        File.Move(tmp, _licenseFile, overwrite: true);

        lock (_cacheLock)
        {
            _cachedRawToken = cleaned;
            _cachedStatus = status;
        }

        return status;
    }

    public void Deactivate()
    {
        lock (_cacheLock)
        {
            if (File.Exists(_licenseFile))
                File.Delete(_licenseFile);
            _cachedRawToken = null;
            _cachedStatus = ValidateToken(null, MachineId, DateTime.Today);
        }
    }

    public static LicenseStatusDto ValidateToken(
        string? rawToken,
        string machineId,
        DateTime today,
        byte[]? overridePublicKeySpki = null)
    {
        var token = NormalizeTokenInput(rawToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            return new LicenseStatusDto(
                false,
                "Unlicensed",
                machineId,
                null,
                null,
                null,
                null,
                null,
                null,
                "Aucune licence active. Saisissez une clé de licence valide pour utiliser l'application.");
        }

        if (!token.StartsWith("KP1-", StringComparison.Ordinal))
        {
            return new LicenseStatusDto(
                false,
                "InvalidFormat",
                machineId,
                null,
                null,
                null,
                null,
                null,
                null,
                "Format de clé invalide (la clé doit commencer par KP1-).");
        }

        var body = token[4..];
        var dotIndex = body.IndexOf('.');
        if (dotIndex <= 0 || dotIndex >= body.Length - 1)
        {
            return new LicenseStatusDto(
                false,
                "InvalidFormat",
                machineId,
                null,
                null,
                null,
                null,
                null,
                null,
                "Clé de licence incomplète ou mal formée.");
        }

        byte[] payloadBytes;
        byte[] signatureBytes;
        try
        {
            payloadBytes = Base64UrlDecode(body[..dotIndex]);
            signatureBytes = Base64UrlDecode(body[(dotIndex + 1)..]);
        }
        catch
        {
            return new LicenseStatusDto(
                false,
                "InvalidFormat",
                machineId,
                null,
                null,
                null,
                null,
                null,
                null,
                "Encodage de clé de licence invalide.");
        }

        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(overridePublicKeySpki ?? Convert.FromBase64String(EmbeddedPublicKeySpkiBase64), out _);
            var validSig = ecdsa.VerifyData(
                payloadBytes,
                signatureBytes,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

            if (!validSig)
            {
                return new LicenseStatusDto(
                    false,
                    "InvalidSignature",
                    machineId,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    "Signature cryptographique invalide : cette clé n'a pas été émise par Keyce Pressing.");
            }
        }
        catch
        {
            return new LicenseStatusDto(
                false,
                "InvalidSignature",
                machineId,
                null,
                null,
                null,
                null,
                null,
                null,
                "Impossible de vérifier la signature de la licence.");
        }

        LicensePayloadDto? payload;
        try
        {
            payload = JsonSerializer.Deserialize<LicensePayloadDto>(payloadBytes, JsonOptions);
        }
        catch
        {
            payload = null;
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.LicenseId) || string.IsNullOrWhiteSpace(payload.CustomerName))
        {
            return new LicenseStatusDto(
                false,
                "InvalidPayload",
                machineId,
                null,
                null,
                null,
                null,
                null,
                null,
                "Contenu de licence corrompu.");
        }

        var targetMachine = string.IsNullOrWhiteSpace(payload.MachineFingerprint) ? "*" : payload.MachineFingerprint.Trim();
        if (targetMachine != "*" && !string.Equals(targetMachine, machineId, StringComparison.OrdinalIgnoreCase))
        {
            return new LicenseStatusDto(
                false,
                "MachineMismatch",
                machineId,
                payload.LicenseId,
                payload.CustomerName,
                payload.Edition,
                payload.ExpiresAt,
                null,
                payload.MaxWorkstations,
                $"Cette clé est liée à l'ID Machine {targetMachine}, mais ce serveur a l'ID {machineId}.");
        }

        if (payload.ExpiresAt.HasValue && today.Date > payload.ExpiresAt.Value.Date)
        {
            return new LicenseStatusDto(
                false,
                "Expired",
                machineId,
                payload.LicenseId,
                payload.CustomerName,
                payload.Edition,
                payload.ExpiresAt,
                0,
                payload.MaxWorkstations,
                $"Licence expirée depuis le {payload.ExpiresAt.Value:dd/MM/yyyy}. Renouvelez votre clé.");
        }

        int? daysLeft = payload.ExpiresAt.HasValue
            ? Math.Max(0, (payload.ExpiresAt.Value.Date - today.Date).Days)
            : null;

        var msg = payload.ExpiresAt.HasValue
            ? $"Licence {payload.Edition} active pour {payload.CustomerName} — expire le {payload.ExpiresAt.Value:dd/MM/yyyy} ({daysLeft} j restants)."
            : $"Licence {payload.Edition} perpétuelle active pour {payload.CustomerName}.";

        return new LicenseStatusDto(
            true,
            "Active",
            machineId,
            payload.LicenseId,
            payload.CustomerName,
            payload.Edition,
            payload.ExpiresAt,
            daysLeft,
            payload.MaxWorkstations,
            msg);
    }

    internal static string ComputeMachineFingerprint()
    {
        var guid = "";
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                guid = key?.GetValue("MachineGuid")?.ToString() ?? "";
            }
            catch { }
        }

        var seed = $"KeycePressing|{Environment.MachineName}|{Environment.OSVersion.Platform}|{guid}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        var hex = Convert.ToHexString(hash)[..16];
        return $"KP-{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    private static string NormalizeTokenInput(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? ""
            : string.Concat(raw.Where(c => !char.IsWhiteSpace(c)));

    private static byte[] Base64UrlDecode(string input)
    {
        var padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }

    private sealed record LicensePayloadDto(
        string LicenseId,
        string CustomerName,
        string Edition,
        string MachineFingerprint,
        DateTime IssuedAt,
        DateTime? ExpiresAt,
        int MaxWorkstations);
}

public sealed record LicenseStatusDto(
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

public sealed record ActivateLicenseInput(string LicenseKey);

public static class LicenseEndpoints
{
    public static void MapLicenseEndpoints(this WebApplication app)
    {
        app.MapGet("/api/license/status", (LicenseService licenses) =>
            Results.Ok(licenses.GetStatus()));

        app.MapPost("/api/license/activate", async (ActivateLicenseInput input, LicenseService licenses, CancellationToken ct) =>
        {
            try
            {
                var status = await licenses.ActivateAsync(input.LicenseKey, ct);
                return Results.Ok(status);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { message = ex.Message });
            }
        });

        app.MapDelete("/api/admin/license", (HttpContext context, SessionService sessions, LicenseService licenses) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            if (!user.IsAdmin) return Results.StatusCode(StatusCodes.Status403Forbidden);
            licenses.Deactivate();
            return Results.Ok(licenses.GetStatus());
        });
    }
}
