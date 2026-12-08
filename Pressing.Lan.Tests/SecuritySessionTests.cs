using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Pressing.Lan.Api.Services;
using Pressing.LicenseGenerator;

namespace Pressing.Lan.Tests;

/// <summary>
/// Tests unitaires de sécurité : hachage des mots de passe, sessions et validation des licences.
/// </summary>
public sealed class SecuritySessionTests
{
    private static SessionService CreateSessionService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PressingDatabase"] = "Server=127.0.0.1;Port=3306;Database=pressing_lan;User ID=test;"
            })
            .Build();
        return new SessionService(new DatabaseConnectionFactory(config), NullLogger<SessionService>.Instance);
    }

    // Vérifie que le bon mot de passe est accepté après hachage,
    // et qu'un mauvais mot de passe ou un format invalide est refusé.
    [Fact]
    public void HashAndVerifyPassword_RoundTripsCorrectly()
    {
        var encoded = SessionService.HashPassword("MotDePasseTresSecurise#2026");

        Assert.Contains(':', encoded);
        Assert.True(SessionService.VerifyPassword("MotDePasseTresSecurise#2026", encoded));
        Assert.False(SessionService.VerifyPassword("MauvaisMotDePasse", encoded));
        Assert.False(SessionService.VerifyPassword("test", "format-invalide"));
    }

    [Fact]
    public void HashToken_IsDeterministicSha256Hex()
    {
        var h1 = SessionService.HashToken("mon-jeton-secret");
        var h2 = SessionService.HashToken("mon-jeton-secret");
        var h3 = SessionService.HashToken("autre-jeton");

        Assert.Equal(64, h1.Length);
        Assert.Equal(h1, h2);
        Assert.NotEqual(h1, h3);
    }

    [Fact]
    public void BruteForceProtection_LocksAfterFiveFailedAttempts()
    {
        var service = CreateSessionService();
        const string ip = "192.168.1.42";
        const string email = "Employe@Pressing.local";
        var key = SessionService.BuildAttemptKey(ip, email);

        for (var i = 0; i < 4; i++)
        {
            service.RecordFailedLogin(key, email, ip);
            Assert.False(service.IsLoginBlocked(ip, email, out _));
        }

        // 5e échec => verrouillage 5 min
        service.RecordFailedLogin(key, email, ip);
        Assert.True(service.IsLoginBlocked(ip, email, out var retryAfter));
        Assert.True(retryAfter > TimeSpan.FromMinutes(4));

        // Une autre adresse email ou IP reste libre
        Assert.False(service.IsLoginBlocked("192.168.1.99", email, out _));
    }

    [Fact]
    public void OpenRouterMaskKey_HidesSecretMiddleCharacters()
    {
        Assert.Null(OpenRouterAssistantService.MaskKey(null));
        Assert.Null(OpenRouterAssistantService.MaskKey("   "));
        Assert.Equal("****", OpenRouterAssistantService.MaskKey("short"));
        Assert.Equal("sk-or-...6789", OpenRouterAssistantService.MaskKey("sk-or-v1-1234567890abcdef6789"));
    }

    [Fact]
    public void OpenRouterSystemPrompt_IncludesRoleAndBusinessContext()
    {
        var admin = new StaffSession(Guid.NewGuid(), "admin@test.local", "Johan", true);
        var prompt = OpenRouterAssistantService.BuildSystemPrompt(admin, "Clients : 12");

        Assert.Contains("Administrateur", prompt);
        Assert.Contains("Clients : 12", prompt);
    }

    [Fact]
    public void ScheduledBackup_TriggersAtConfiguredTimeAndAvoidsDuplicatesSameDay()
    {
        var day = new DateTime(2026, 12, 5, 18, 0, 30);

        // Avant l'heure prévue => ne déclenche pas
        var before = new DatabaseBackupService.BackupScheduleState(true, "18:30", 30, true, null, null);
        Assert.False(DatabaseBackupService.ShouldRunScheduledBackup(day, before));

        // À l'heure exacte => déclenche
        var atExact = new DatabaseBackupService.BackupScheduleState(true, "18:00", 30, false, null, null);
        Assert.True(DatabaseBackupService.ShouldRunScheduledBackup(day, atExact));

        // Déjà exécutée aujourd'hui => ne relance pas en boucle
        var alreadyDone = new DatabaseBackupService.BackupScheduleState(true, "18:00", 30, true, day.AddSeconds(-10), null);
        Assert.False(DatabaseBackupService.ShouldRunScheduledBackup(day.AddMinutes(5), alreadyDone));

        // Mode rattrapage activé 2h après l'heure prévue => rattrape
        var catchUp = new DatabaseBackupService.BackupScheduleState(true, "16:00", 30, true, day.AddDays(-1), null);
        Assert.True(DatabaseBackupService.ShouldRunScheduledBackup(day, catchUp));
    }

    [Fact]
    public void LoyaltyAndImageDetection_BehaveAsExpected()
    {
        Assert.Equal(15, ItemMediaAndLoyaltyEndpoints.ComputeEarnedLoyaltyPoints(15500m));
        Assert.Equal(0, ItemMediaAndLoyaltyEndpoints.ComputeEarnedLoyaltyPoints(500m));
        Assert.Equal(0, ItemMediaAndLoyaltyEndpoints.ComputeEarnedLoyaltyPoints(-100m));

        Assert.Equal(".jpg", ItemMediaAndLoyaltyEndpoints.DetectImageExtension([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal(".png", ItemMediaAndLoyaltyEndpoints.DetectImageExtension([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.Equal(".bmp", ItemMediaAndLoyaltyEndpoints.DetectImageExtension([0x42, 0x4D, 0x00, 0x01]));
        Assert.Null(ItemMediaAndLoyaltyEndpoints.DetectImageExtension([0x00, 0x01, 0x02, 0x03]));
    }

    [Fact]
    public void LanCertificateService_CreatesValidSelfSignedCertificate()
    {
        var service = new LanCertificateService();
        var cert = service.GetOrCreateServerCertificate();

        Assert.Contains("KeycePressingLAN", cert.Subject);
        Assert.True(cert.HasPrivateKey);
        Assert.True(cert.NotAfter > DateTime.Now.AddDays(30));
    }

    [Fact]
    public void AgentTools_RespectAdminVsEmployeeRbacDefinitions()
    {
        var employeeToolsJson = JsonSerializer.Serialize(AgentToolsExecutor.GetToolDefinitions(isAdmin: false));
        var adminToolsJson = JsonSerializer.Serialize(AgentToolsExecutor.GetToolDefinitions(isAdmin: true));

        Assert.Equal(9, AgentToolsExecutor.GetToolDefinitions(isAdmin: false).Length);
        Assert.Equal(11, AgentToolsExecutor.GetToolDefinitions(isAdmin: true).Length);

        Assert.Contains("prepare_whatsapp_reminder", employeeToolsJson);
        Assert.Contains("send_ready_email", employeeToolsJson);
        Assert.DoesNotContain("get_finance_summary", employeeToolsJson);
        Assert.DoesNotContain("record_expense", employeeToolsJson);

        Assert.Contains("get_finance_summary", adminToolsJson);
        Assert.Contains("record_expense", adminToolsJson);
    }

    [Fact]
    public async Task AgentToolsExecutor_BlocksEmployeeFromFinanceTools()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PressingDatabase"] = "Server=127.0.0.1;Port=3306;Database=pressing_lan;User ID=test;"
            })
            .Build();
        var executor = new AgentToolsExecutor(
            new DatabaseConnectionFactory(config),
            new EmailNotificationService(config, new EphemeralDataProtectionProvider()));
        var employee = new StaffSession(Guid.NewGuid(), "emp@test.local", "Employé Test", IsAdmin: false);
        var actions = new List<AssistantActionDto>();

        var financeRes = await executor.ExecuteAsync("get_finance_summary", "{}", employee, actions, CancellationToken.None);
        var expenseRes = await executor.ExecuteAsync("record_expense", """{"category":"Autre","amount":500}""", employee, actions, CancellationToken.None);

        Assert.Contains("administrateur", financeRes);
        Assert.Contains("administrateur", expenseRes);
        Assert.Empty(actions);
    }

    [Fact]
    public void AssistantHistory_BuildConversationTitle_FormatsAndTruncatesCleanly()
    {
        Assert.Equal("Nouvelle discussion", AssistantHistoryService.BuildConversationTitle("   \r\n  "));
        Assert.Equal("Relancer les clients prêts", AssistantHistoryService.BuildConversationTitle("  Relancer\n  les   clients prêts  "));

        var longPrompt = new string('a', 90);
        var title = AssistantHistoryService.BuildConversationTitle(longPrompt);
        Assert.Equal(72, title.Length);
        Assert.EndsWith("...", title);
    }

    [Fact]
    public void LicenseSigningAndVerification_ValidatesSignatureMachineAndExpiry()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pubSpki = ecdsa.ExportSubjectPublicKeyInfo();
        var today = new DateTime(2026, 12, 6);
        var machine = LicenseService.ComputeMachineFingerprint();

        Assert.StartsWith("KP-", machine);
        Assert.Equal(22, machine.Length);

        // 1. Clé universelle valide
        var universalPayload = new LicensePayload("LIC-TEST-01", "Pressing Test", "Pro", "*", today, today.AddDays(30), 5);
        var universalToken = LicenseSigner.GenerateSignedKey(ecdsa, universalPayload);
        var ok = LicenseService.ValidateToken(universalToken, machine, today, pubSpki);
        Assert.True(ok.IsValid);
        Assert.Equal("Active", ok.Status);
        Assert.Equal(30, ok.DaysRemaining);

        // 2. Clé liée à une autre machine => refusée
        var otherMachinePayload = new LicensePayload("LIC-TEST-02", "Pressing Test", "Pro", "KP-0000-1111-2222-3333", today, null, 10);
        var otherToken = LicenseSigner.GenerateSignedKey(ecdsa, otherMachinePayload);
        var mismatch = LicenseService.ValidateToken(otherToken, machine, today, pubSpki);
        Assert.False(mismatch.IsValid);
        Assert.Equal("MachineMismatch", mismatch.Status);

        // 3. Clé expirée => refusée
        var expiredPayload = new LicensePayload("LIC-TEST-03", "Pressing Test", "Standard", machine, today.AddDays(-40), today.AddDays(-1), 3);
        var expiredToken = LicenseSigner.GenerateSignedKey(ecdsa, expiredPayload);
        var expired = LicenseService.ValidateToken(expiredToken, machine, today, pubSpki);
        Assert.False(expired.IsValid);
        Assert.Equal("Expired", expired.Status);

        // 4. Clé altérée => signature invalide
        var parts = universalToken.Split('.');
        var tamperedChar = parts[0][^1] == 'A' ? 'B' : 'A';
        var tampered = parts[0][..^1] + tamperedChar + "." + parts[1];
        var forged = LicenseService.ValidateToken(tampered, machine, today, pubSpki);
        Assert.False(forged.IsValid);
        Assert.Equal("InvalidSignature", forged.Status);
    }
}
