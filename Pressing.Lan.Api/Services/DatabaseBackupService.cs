using System.Diagnostics;
using System.Text;
using MySqlConnector;

namespace Pressing.Lan.Api.Services;

public sealed record BackupCreated(string FileName, DateTime CreatedAt, string Directory);

public sealed class DatabaseBackupService(IConfiguration configuration, ILogger<DatabaseBackupService> logger)
{
    public string BackupDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PressingPro", "Backups");

    public async Task<BackupCreated> CreateAsync(CancellationToken cancellationToken)
    {
        var dumpPath=FindDumpUtility();
        var connectionString=configuration.GetConnectionString("PressingDatabase")
            ?? throw new InvalidOperationException("La connexion MariaDB n’est pas configurée.");
        var db=new MySqlConnectionStringBuilder(connectionString);
        Directory.CreateDirectory(BackupDirectory);
        var stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var fileName=$"pressing-{stamp}.sql";
        var outputPath=Path.Combine(BackupDirectory,fileName);
        var temporaryOutput=outputPath+".tmp";
        var defaultsFile=Path.Combine(Path.GetTempPath(),"pressing-db-"+Guid.NewGuid().ToString("N")+".ini");
        var ini="[client]\r\nuser="+QuoteIni(db.UserID)+"\r\npassword="+QuoteIni(db.Password)+"\r\nhost="+QuoteIni(db.Server)+"\r\nport="+db.Port+"\r\n";
        await File.WriteAllTextAsync(defaultsFile,ini,new UTF8Encoding(false),cancellationToken);
        try
        {
            var start=new ProcessStartInfo(dumpPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            start.ArgumentList.Add("--defaults-extra-file="+defaultsFile);
            start.ArgumentList.Add("--single-transaction");start.ArgumentList.Add("--skip-triggers");start.ArgumentList.Add("--databases");start.ArgumentList.Add(db.Database);start.ArgumentList.Add("--result-file="+temporaryOutput);
            using var process=Process.Start(start)??throw new InvalidOperationException("Impossible de lancer l’utilitaire de sauvegarde MariaDB.");
            var errorTask=process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var error=await errorTask;
            if(process.ExitCode!=0)throw new InvalidOperationException("La sauvegarde MariaDB a échoué. "+error.Trim());
            if(!File.Exists(temporaryOutput)||new FileInfo(temporaryOutput).Length==0)throw new InvalidOperationException("MariaDB a produit un fichier de sauvegarde vide.");
            File.Move(temporaryOutput,outputPath);
            DeleteOldBackups();
            logger.LogInformation("Sauvegarde MariaDB créée : {BackupFile}",outputPath);
            return new(fileName,DateTime.Now,BackupDirectory);
        }
        catch
        {
            if(File.Exists(temporaryOutput))File.Delete(temporaryOutput);
            throw;
        }
        finally { try{File.Delete(defaultsFile);}catch(IOException){} }
    }

    private static string FindDumpUtility()
    {
        var configured=Environment.GetEnvironmentVariable("PRESSING_MYSQLDUMP_PATH");
        var candidates=new[]{configured,@"C:\xampp\mysql\bin\mariadb-dump.exe",@"C:\xampp\mysql\bin\mysqldump.exe",Path.Combine(AppContext.BaseDirectory,"mariadb-dump.exe"),Path.Combine(AppContext.BaseDirectory,"mysqldump.exe")};
        var match=candidates.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x)&&File.Exists(x));
        if(match is not null)return match;
        throw new InvalidOperationException("Utilitaire mysqldump introuvable. Installe XAMPP sur le poste serveur ou définis PRESSING_MYSQLDUMP_PATH vers mysqldump.exe.");
    }

    private void DeleteOldBackups()
    {
        foreach(var file in Directory.EnumerateFiles(BackupDirectory,"pressing-*.sql").Select(x=>new FileInfo(x)).Where(x=>x.LastWriteTime<DateTime.Now.AddDays(-30)))
            try{file.Delete();}catch(IOException ex){logger.LogWarning(ex,"Impossible de supprimer l’ancienne sauvegarde {BackupFile}",file.FullName);}
    }

    private static string QuoteIni(string value)=>"\""+value.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
}

public sealed class DatabaseBackupWorker(DatabaseBackupService backups,ILogger<DatabaseBackupWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            var now=DateTime.Now;var next=now.Date.AddHours(2);if(next<=now)next=next.AddDays(1);
            try{await Task.Delay(next-now,stoppingToken);var result=await backups.CreateAsync(stoppingToken);logger.LogInformation("Sauvegarde quotidienne créée : {BackupFile}",result.FileName);}
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception ex){logger.LogError(ex,"La sauvegarde quotidienne MariaDB a échoué.");}
        }
    }
}
