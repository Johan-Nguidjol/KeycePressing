using System.IO;
using System.Windows;

namespace Pressing.LicenseGenerator;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length > 0)
        {
            if (Array.Exists(e.Args, a => a == "--init-key"))
            {
                using var key = LicenseSigner.EnsureOrLoadPrivateKey();
                var pub = LicenseSigner.GetPublicKeySpkiBase64(key);
                var outIdx = Array.IndexOf(e.Args, "--out");
                if (outIdx >= 0 && outIdx + 1 < e.Args.Length)
                    File.WriteAllText(e.Args[outIdx + 1], pub);
                Console.WriteLine(pub);
                Shutdown(0);
                return;
            }

            if (Array.Exists(e.Args, a => a == "--generate"))
            {
                using var key = LicenseSigner.EnsureOrLoadPrivateKey();
                var customer = GetArg(e.Args, "--customer") ?? "Client Pressing";
                var machine = GetArg(e.Args, "--machine") ?? "*";
                var edition = GetArg(e.Args, "--edition") ?? "Pro";
                var daysText = GetArg(e.Args, "--days");
                DateTime? expiry = int.TryParse(daysText, out var d) && d > 0 ? DateTime.Today.AddDays(d) : null;
                var maxWs = int.TryParse(GetArg(e.Args, "--max-workstations"), out var ws) ? ws : 10;

                var id = "LIC-" + DateTime.Now.ToString("yyyyMMdd") + "-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
                var payload = new LicensePayload(id, customer, edition, machine, DateTime.Today, expiry, maxWs);
                var token = LicenseSigner.GenerateSignedKey(key, payload);
                LicenseSigner.SaveToHistory(new IssuedLicenseEntry(id, customer, edition, machine, DateTime.Today, expiry, maxWs, token));

                var outFile = GetArg(e.Args, "--out");
                if (!string.IsNullOrWhiteSpace(outFile))
                    File.WriteAllText(outFile, token);
                Console.WriteLine(token);
                Shutdown(0);
                return;
            }
        }

        var win = new MainWindow();
        win.Show();
    }

    private static string? GetArg(string[] args, string flag)
    {
        var idx = Array.IndexOf(args, flag);
        return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
    }
}
