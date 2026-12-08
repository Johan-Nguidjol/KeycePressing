using System.Diagnostics;
using System.Globalization;
using System.Text;
using MySqlConnector;

namespace Pressing.Lan.Api.Services;

public sealed record BackupCreated(string FileName, DateTime CreatedAt, string Directory);
public sealed record BackupFileItem(string FileName, DateTime CreatedAt, long SizeBytes);
public sealed record BackupScheduleInput(bool Enabled, string Time, int RetentionDays, bool CatchUpMissed);
public sealed record BackupOverviewDto(
    bool Enabled,
    string Time,
    int RetentionDays,
    bool CatchUpMissed,
    string BackupDirectory,
    DateTime? LastRunAt,
    string? LastStatus,
    DateTime? NextScheduledAt,
    List<BackupFileItem> Files);

/// <summary>
/// Gère les sauvegardes automatiques/manuelles de la base MariaDB et la rétention des fichiers.
/// </summary>
public sealed class DatabaseBackupService(
    IConfiguration configuration,
    DatabaseConnectionFactory database,
    ILogger<DatabaseBackupService> logger)
{
    public string BackupDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "PressingPro",
        "Backups");

    public async Task<BackupOverviewDto> GetOverviewAsync(CancellationToken ct)
    {
        var schedule = await LoadScheduleAsync(ct);
        Directory.CreateDirectory(BackupDirectory);
        var files = Directory.EnumerateFiles(BackupDirectory, "pressing-*.sql")
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTime)
            .Take(20)
            .Select(f => new BackupFileItem(f.Name, f.LastWriteTime, f.Length))
            .ToList();

        var nextRun = ComputeNextScheduledTime(
            DateTime.Now,
            schedule.Enabled,
            schedule.Time,
            schedule.LastRunAt);

        return new BackupOverviewDto(
            schedule.Enabled,
            schedule.Time,
            schedule.RetentionDays,
            schedule.CatchUpMissed,
            BackupDirectory,
            schedule.LastRunAt,
            schedule.LastStatus,
            nextRun,
            files);
    }

    public async Task<BackupOverviewDto> SaveScheduleAsync(BackupScheduleInput input, CancellationToken ct)
    {
        if (!TryParseTime(input.Time, out var parsedTime))
            throw new ArgumentException("Format d'heure invalide. Utilise le format HH:mm (ex. 18:30).");
        var retention = Math.Clamp(input.RetentionDays, 1, 365);
        var formattedTime = parsedTime.ToString("HH:mm", CultureInfo.InvariantCulture);

        await using var connection = await database.OpenAsync(ct);
        await using var cmd = new MySqlCommand("""
            UPDATE pressing_settings
            SET auto_backup_enabled=@enabled,
                auto_backup_time=@time,
                backup_retention_days=@retention,
                backup_catchup_missed=@catchup
            WHERE id=1
            """, connection);
        cmd.Parameters.AddWithValue("@enabled", input.Enabled);
        cmd.Parameters.AddWithValue("@time", formattedTime);
        cmd.Parameters.AddWithValue("@retention", retention);
        cmd.Parameters.AddWithValue("@catchup", input.CatchUpMissed);
        await cmd.ExecuteNonQueryAsync(ct);

        logger.LogInformation("Planification de sauvegarde mise à jour : actif={Enabled}, heure={Time}, rétention={Retention}j.", input.Enabled, formattedTime, retention);
        return await GetOverviewAsync(ct);
    }

    public async Task<BackupCreated> CreateAsync(CancellationToken cancellationToken, bool isAutomatic = false)
    {
        var retentionDays = 30;
        try
        {
            var s = await LoadScheduleAsync(cancellationToken);
            retentionDays = s.RetentionDays;
        }
        catch { /* fallback 30j */ }

        var dumpPath = FindDumpUtility();
        var connectionString = configuration.GetConnectionString("PressingDatabase")
            ?? throw new InvalidOperationException("La connexion MariaDB n’est pas configurée.");
        var db = new MySqlConnectionStringBuilder(connectionString);
        Directory.CreateDirectory(BackupDirectory);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var fileName = $"pressing-{stamp}.sql";
        var outputPath = Path.Combine(BackupDirectory, fileName);
        var temporaryOutput = outputPath + ".tmp";
        var defaultsFile = Path.Combine(Path.GetTempPath(), "pressing-db-" + Guid.NewGuid().ToString("N") + ".ini");
        var ini = "[client]\r\nuser=" + QuoteIni(db.UserID) + "\r\npassword=" + QuoteIni(db.Password) + "\r\nhost=" + QuoteIni(db.Server) + "\r\nport=" + db.Port + "\r\n";
        await File.WriteAllTextAsync(defaultsFile, ini, new UTF8Encoding(false), cancellationToken);
        try
        {
            var start = new ProcessStartInfo(dumpPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            start.ArgumentList.Add("--defaults-extra-file=" + defaultsFile);
            start.ArgumentList.Add("--single-transaction");
            start.ArgumentList.Add("--skip-triggers");
            start.ArgumentList.Add("--databases");
            start.ArgumentList.Add(db.Database);
            start.ArgumentList.Add("--result-file=" + temporaryOutput);

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Impossible de lancer l’utilitaire de sauvegarde MariaDB.");
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var error = await errorTask;
            if (process.ExitCode != 0) throw new InvalidOperationException("La sauvegarde MariaDB a échoué. " + error.Trim());
            if (!File.Exists(temporaryOutput) || new FileInfo(temporaryOutput).Length == 0)
                throw new InvalidOperationException("MariaDB a produit un fichier de sauvegarde vide.");

            File.Move(temporaryOutput, outputPath);
            DeleteOldBackups(retentionDays);
            var createdAt = DateTime.Now;
            await RecordBackupOutcomeAsync(createdAt, $"{(isAutomatic ? "Auto" : "Manuelle")} réussie : {fileName}", cancellationToken);
            logger.LogInformation("Sauvegarde MariaDB créée : {BackupFile}", outputPath);
            return new(fileName, createdAt, BackupDirectory);
        }
        catch (Exception ex)
        {
            if (File.Exists(temporaryOutput)) File.Delete(temporaryOutput);
            await RecordBackupOutcomeAsync(null, $"Échec : {ex.Message}", CancellationToken.None);
            throw;
        }
        finally
        {
            try { File.Delete(defaultsFile); } catch (IOException) { }
        }
    }

    internal async Task<BackupScheduleState> LoadScheduleAsync(CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await using var cmd = new MySqlCommand("""
            SELECT auto_backup_enabled, auto_backup_time, backup_retention_days,
                   backup_catchup_missed, last_auto_backup_at, last_auto_backup_status
            FROM pressing_settings WHERE id=1
            """, connection);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct))
            return new BackupScheduleState(true, "18:00", 30, true, null, null);

        return new BackupScheduleState(
            r.GetBoolean(0),
            r.IsDBNull(1) ? "18:00" : r.GetString(1),
            r.IsDBNull(2) ? 30 : Math.Clamp(r.GetInt32(2), 1, 365),
            r.IsDBNull(3) || r.GetBoolean(3),
            r.IsDBNull(4) ? null : r.GetDateTime(4),
            r.IsDBNull(5) ? null : r.GetString(5));
    }

    private async Task RecordBackupOutcomeAsync(DateTime? ranAt, string status, CancellationToken ct)
    {
        try
        {
            var trimmed = status.Length > 250 ? status[..250] : status;
            await using var connection = await database.OpenAsync(ct);
            await using var cmd = new MySqlCommand(
                ranAt.HasValue
                    ? "UPDATE pressing_settings SET last_auto_backup_at=@at, last_auto_backup_status=@status WHERE id=1"
                    : "UPDATE pressing_settings SET last_auto_backup_status=@status WHERE id=1",
                connection);
            if (ranAt.HasValue) cmd.Parameters.AddWithValue("@at", ranAt.Value);
            cmd.Parameters.AddWithValue("@status", trimmed);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Impossible d'enregistrer le statut de sauvegarde en base.");
        }
    }

    private static string FindDumpUtility()
    {
        var configured = Environment.GetEnvironmentVariable("PRESSING_MYSQLDUMP_PATH");
        var candidates = new[]
        {
            configured,
            @"C:\xampp\mysql\bin\mariadb-dump.exe",
            @"C:\xampp\mysql\bin\mysqldump.exe",
            Path.Combine(AppContext.BaseDirectory, "mariadb-dump.exe"),
            Path.Combine(AppContext.BaseDirectory, "mysqldump.exe")
        };
        var match = candidates.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x) && File.Exists(x));
        if (match is not null) return match;
        throw new InvalidOperationException("Utilitaire mysqldump introuvable. Installe XAMPP sur le poste serveur ou définis PRESSING_MYSQLDUMP_PATH vers mysqldump.exe.");
    }

    private void DeleteOldBackups(int retentionDays)
    {
        var cutoff = DateTime.Now.AddDays(-Math.Clamp(retentionDays, 1, 365));
        foreach (var file in Directory.EnumerateFiles(BackupDirectory, "pressing-*.sql")
            .Select(x => new FileInfo(x))
            .Where(x => x.LastWriteTime < cutoff))
        {
            try { file.Delete(); }
            catch (IOException ex) { logger.LogWarning(ex, "Impossible de supprimer l’ancienne sauvegarde {BackupFile}", file.FullName); }
        }
    }

    internal static bool TryParseTime(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact((value ?? "").Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    internal static bool ShouldRunScheduledBackup(DateTime now, BackupScheduleState state)
    {
        if (!state.Enabled || !TryParseTime(state.Time, out var scheduledTime))
            return false;

        var scheduledToday = now.Date.Add(scheduledTime.ToTimeSpan());
        if (now < scheduledToday)
            return false;

        // Déjà exécutée aujourd'hui après l'heure planifiée (ou aujourd'hui tout court)
        if (state.LastRunAt.HasValue && state.LastRunAt.Value.Date == now.Date && state.LastRunAt.Value >= scheduledToday)
            return false;

        if (state.CatchUpMissed)
            return true;

        // Mode heure stricte : déclenchement dans les 3 minutes suivant l'heure prévue
        return now - scheduledToday <= TimeSpan.FromMinutes(3);
    }

    internal static DateTime? ComputeNextScheduledTime(DateTime now, bool enabled, string? timeText, DateTime? lastRunAt)
    {
        if (!enabled || !TryParseTime(timeText, out var t))
            return null;
        var todayRun = now.Date.Add(t.ToTimeSpan());
        if (now < todayRun && !(lastRunAt.HasValue && lastRunAt.Value.Date == now.Date && lastRunAt.Value >= todayRun))
            return todayRun;
        if (now >= todayRun && (!lastRunAt.HasValue || lastRunAt.Value < todayRun))
            return todayRun;
        return todayRun.AddDays(1);
    }

    private static string QuoteIni(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    internal sealed record BackupScheduleState(
        bool Enabled,
        string Time,
        int RetentionDays,
        bool CatchUpMissed,
        DateTime? LastRunAt,
        string? LastStatus);
}

public sealed class DatabaseBackupWorker(DatabaseBackupService backups, ILogger<DatabaseBackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Vérification régulière toutes les 30s : s'adapte immédiatement si l'admin change l'heure
        // et fonctionne dès que la machine est allumée et connectée à MariaDB.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                var schedule = await backups.LoadScheduleAsync(stoppingToken);
                if (DatabaseBackupService.ShouldRunScheduledBackup(DateTime.Now, schedule))
                {
                    var result = await backups.CreateAsync(stoppingToken, isAutomatic: true);
                    logger.LogInformation("Sauvegarde automatique planifiée ({Time}) créée : {BackupFile}", schedule.Time, result.FileName);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Vérification ou exécution de la sauvegarde automatique impossible (MariaDB indisponible ?).");
            }
        }
    }
}
