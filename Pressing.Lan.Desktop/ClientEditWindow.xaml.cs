using System.Windows;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de création et de modification d'une fiche client.

/// </summary>

public partial class ClientEditWindow : Window
{
    public ClientInput Client { get; private set; } = new("", "", "", null);
    public ClientEditWindow(ClientRecord? client)
    {
        InitializeComponent();
        if (client is null) return;
        Heading.Text = "Modifier la fiche client";
        LastNameInput.Text = client.LastName;
        FirstNameInput.Text = client.FirstName;
        PhoneInput.Text = client.PhoneNumber;
        WhatsAppInput.Text = client.WhatsAppNumber;
        EmailInput.Text = client.Email;
    }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LastNameInput.Text) || string.IsNullOrWhiteSpace(FirstNameInput.Text) || string.IsNullOrWhiteSpace(PhoneInput.Text))
        {
            MessageBox.Show(this, "Le nom, le prénom et le téléphone sont obligatoires.", "Fiche incomplète", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var email=EmailInput.Text.Trim();
        if(email.Length>0&&!System.Net.Mail.MailAddress.TryCreate(email,out _)){MessageBox.Show(this,"Saisis une adresse e-mail valide ou laisse le champ vide.","Adresse e-mail invalide",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
        Client = new ClientInput(LastNameInput.Text.Trim(), FirstNameInput.Text.Trim(), PhoneInput.Text.Trim(), string.IsNullOrWhiteSpace(WhatsAppInput.Text) ? null : WhatsAppInput.Text.Trim(),string.IsNullOrWhiteSpace(email)?null:email);
        DialogResult = true;
    }
}
