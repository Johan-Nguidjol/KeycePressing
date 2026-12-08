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
