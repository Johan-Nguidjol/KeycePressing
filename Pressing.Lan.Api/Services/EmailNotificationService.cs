using System.Net;
using System.Net.Mail;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Envoie les notifications par e-mail aux clients (via SMTP iCloud) et chiffre le mot de passe d'application.
/// </summary>
public sealed class EmailNotificationService(IConfiguration configuration, IDataProtectionProvider protectionProvider)
{
    private const string DefaultSender = "johannguidjol@icloud.com";
    private readonly IDataProtector _protector = protectionProvider.CreateProtector("PressingPro.ICloudSmtpPassword.v1");
    private readonly string _passwordFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PressingPro", "icloud-smtp-password.bin");
    public string SenderAddress => configuration["PRESSING_SMTP_FROM"] ?? DefaultSender;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration["PRESSING_SMTP_APP_PASSWORD"]) || File.Exists(_passwordFile);

    public async Task SaveAppPasswordAsync(string appPassword, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_passwordFile)!;
        Directory.CreateDirectory(directory);
        var protectedPassword = _protector.Protect(appPassword);
        var temporary = _passwordFile + ".tmp";
        await File.WriteAllTextAsync(temporary, protectedPassword, cancellationToken);
        File.Move(temporary, _passwordFile, true);
    }

    public async Task SendReadyNoticeAsync(string destination,string clientName,string ticketNumber,string articles,string businessName,decimal balance,string currency,CancellationToken cancellationToken)
    {
        var password=GetPassword();
        if(string.IsNullOrWhiteSpace(password))throw new InvalidOperationException("L’envoi direct n’est pas configuré. Ajoute le mot de passe spécifique aux apps Apple dans Paramètres > E-mail.");
        using var message=new MailMessage
        {
            From=new MailAddress(SenderAddress,businessName),
            Subject="Votre commande "+ticketNumber+" est prête",
            Body=$"Bonjour {clientName},\r\n\r\nVotre commande {ticketNumber} est prête : {articles}.\r\n"+(balance>0?"Solde restant à régler au retrait : "+balance.ToString("N0")+" "+currency+".\r\n":"Votre commande est déjà réglée.\r\n")+"Vous pouvez venir la retirer au pressing.\r\n\r\nMerci,\r\n"+businessName,
            SubjectEncoding=System.Text.Encoding.UTF8,
            BodyEncoding=System.Text.Encoding.UTF8,
            IsBodyHtml=false
        };
        message.To.Add(new MailAddress(destination));
        using var smtp=new SmtpClient("smtp.mail.me.com",587)
        {
            EnableSsl=true,
            DeliveryMethod=SmtpDeliveryMethod.Network,
            UseDefaultCredentials=false,
            Credentials=new NetworkCredential(SenderAddress,password),
            Timeout=30000
        };
        await smtp.SendMailAsync(message,cancellationToken);
    }

    private string? GetPassword()
    {
        var fromEnvironment=configuration["PRESSING_SMTP_APP_PASSWORD"];
        if(!string.IsNullOrWhiteSpace(fromEnvironment))return fromEnvironment;
        if(!File.Exists(_passwordFile))return null;
        try{return _protector.Unprotect(File.ReadAllText(_passwordFile));}
        catch(CryptographicException){throw new InvalidOperationException("Le mot de passe iCloud enregistré ne peut pas être déchiffré par ce serveur. Saisis-le à nouveau dans les paramètres admin.");}
    }
}
