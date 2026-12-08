using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pressing.LicenseGenerator;

/// <summary>
/// Charge utile signée contenue dans une clé de licence KeycePressing.
/// </summary>
public sealed record LicensePayload(
    string LicenseId,
    string CustomerName,
    string Edition,
    string MachineFingerprint,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    int MaxWorkstations);

public sealed record IssuedLicenseEntry(
    string LicenseId,
    string CustomerName,
    string Edition,
    string MachineFingerprint,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    int MaxWorkstations,
    string LicenseKey)
{
    public string ExpiryLabel => ExpiresAt.HasValue ? ExpiresAt.Value.ToString("dd/MM/yyyy") : "Perpétuelle";
}

public static class LicenseSigner
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string VendorDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PressingProVendor");

    public static string VendorPrivateKeyPath => Path.Combine(VendorDirectory, "vendor-private-key.pem");
    public static string HistoryFilePath => Path.Combine(VendorDirectory, "issued-licenses.json");

    public static ECDsa EnsureOrLoadPrivateKey()
    {
        Directory.CreateDirectory(VendorDirectory);

        var localRepoKey = FindLocalRepoPrivateKeyPath();
        if (!File.Exists(VendorPrivateKeyPath) && localRepoKey is not null && File.Exists(localRepoKey))
        {
            File.Copy(localRepoKey, VendorPrivateKeyPath);
        }

        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (File.Exists(VendorPrivateKeyPath))
        {
            ecdsa.ImportFromPem(File.ReadAllText(VendorPrivateKeyPath, Encoding.UTF8));
        }
        else
        {
            var pem = ecdsa.ExportECPrivateKeyPem();
            File.WriteAllText(VendorPrivateKeyPath, pem, Encoding.UTF8);
        }

        if (localRepoKey is not null && !File.Exists(localRepoKey))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(localRepoKey)!);
            File.WriteAllText(localRepoKey, File.ReadAllText(VendorPrivateKeyPath, Encoding.UTF8), Encoding.UTF8);
        }

        return ecdsa;
    }

    public static string GetPublicKeySpkiBase64(ECDsa key) =>
        Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

    public static string GenerateSignedKey(ECDsa privateKey, LicensePayload payload)
    {
        if (string.IsNullOrWhiteSpace(payload.CustomerName))
            throw new ArgumentException("Le nom du client/pressing est obligatoire.");

        var normalized = payload with
        {
            LicenseId = string.IsNullOrWhiteSpace(payload.LicenseId)
                ? "LIC-" + DateTime.Now.ToString("yyyyMMdd") + "-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()
                : payload.LicenseId.Trim().ToUpperInvariant(),
            CustomerName = payload.CustomerName.Trim(),
            Edition = string.IsNullOrWhiteSpace(payload.Edition) ? "Pro" : payload.Edition.Trim(),
            MachineFingerprint = string.IsNullOrWhiteSpace(payload.MachineFingerprint) ? "*" : payload.MachineFingerprint.Trim().ToUpperInvariant(),
            IssuedAt = payload.IssuedAt.Date,
            ExpiresAt = payload.ExpiresAt?.Date,
            MaxWorkstations = Math.Clamp(payload.MaxWorkstations, 1, 999)
        };

        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(normalized, JsonOptions));
        var signature = privateKey.SignData(payloadBytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"KP1-{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(signature)}";
    }

    public static List<IssuedLicenseEntry> LoadHistory()
    {
        if (!File.Exists(HistoryFilePath)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<IssuedLicenseEntry>>(File.ReadAllText(HistoryFilePath, Encoding.UTF8), JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void SaveToHistory(IssuedLicenseEntry entry)
    {
        Directory.CreateDirectory(VendorDirectory);
        var list = LoadHistory();
        list.Insert(0, entry);
        File.WriteAllText(HistoryFilePath, JsonSerializer.Serialize(list.Take(200), JsonOptions), Encoding.UTF8);
    }

    public static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string? FindLocalRepoPrivateKeyPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
        {
            var apiDir = Path.Combine(dir.FullName, "Pressing.Lan.Api");
            if (Directory.Exists(apiDir))
                return Path.Combine(apiDir, "local", "vendor-license-private.pem");
        }
        return null;
    }
}

