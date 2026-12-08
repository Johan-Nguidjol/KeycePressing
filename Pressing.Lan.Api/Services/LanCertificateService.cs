using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Génère et charge le certificat TLS auto-signé utilisé pour sécuriser l'API sur le réseau local (LAN).
/// </summary>
public sealed class LanCertificateService
{
    private readonly string _certDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PressingPro",
        "Certs");

    private const string PfxFileName = "pressing-lan.pfx";
    private const string CerFileName = "pressing-lan.cer";
    private string PfxPath => Path.Combine(_certDirectory, PfxFileName);
    private string CerPath => Path.Combine(_certDirectory, CerFileName);
    private const string InternalPfxSecret = "KeycePressing-Lan-Cert-2026";

    private X509Certificate2? _cached;

    public X509Certificate2 GetOrCreateServerCertificate()
    {
        if (_cached is not null) return _cached;

        Directory.CreateDirectory(_certDirectory);
        if (File.Exists(PfxPath))
        {
            try
            {
                var loaded = X509CertificateLoader.LoadPkcs12FromFile(
                    PfxPath,
                    InternalPfxSecret,
                    X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet);

                if (loaded.NotAfter > DateTimeOffset.UtcNow.AddDays(30))
                {
                    EnsureCerExported(loaded);
                    _cached = loaded;
                    return _cached;
                }
                loaded.Dispose();
            }
            catch
            {
                /* Régénère un certificat propre si illisible */
            }
        }

        _cached = GenerateSelfSignedCertificate();
        return _cached;
    }

    public byte[] GetPublicCertificateBytes()
    {
        var cert = GetOrCreateServerCertificate();
        if (File.Exists(CerPath)) return File.ReadAllBytes(CerPath);
        return cert.Export(X509ContentType.Cert);
    }

    public string GetThumbprint() => GetOrCreateServerCertificate().Thumbprint;

    private X509Certificate2 GenerateSelfSignedCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=KeycePressingLAN, O=Keyce Pressing",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1")], // Server Authentication
            false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        var hostName = Dns.GetHostName();
        if (!string.IsNullOrWhiteSpace(hostName))
            sanBuilder.AddDnsName(hostName);
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        sanBuilder.AddIpAddress(IPAddress.IPv6Loopback);

        foreach (var ip in GetLocalIPv4Addresses())
            sanBuilder.AddIpAddress(ip);

        request.CertificateExtensions.Add(sanBuilder.Build());

        var now = DateTimeOffset.UtcNow;
        using var cert = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(3));
        var pfxBytes = cert.Export(X509ContentType.Pfx, InternalPfxSecret);
        File.WriteAllBytes(PfxPath, pfxBytes);
        EnsureCerExported(cert);

        return X509CertificateLoader.LoadPkcs12(
            pfxBytes,
            InternalPfxSecret,
            X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet);
    }

    private void EnsureCerExported(X509Certificate2 cert)
    {
        var cerBytes = cert.Export(X509ContentType.Cert);
        File.WriteAllBytes(CerPath, cerBytes);
    }

    internal static IEnumerable<IPAddress> GetLocalIPv4Addresses()
    {
        var seen = new HashSet<IPAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(ua.Address) &&
                        seen.Add(ua.Address))
                    {
                        yield return ua.Address;
                    }
                }
            }
        }
        finally { }
    }
}
