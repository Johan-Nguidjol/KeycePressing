using System.Net.Mail;
using System.Windows;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class PortalAccountWindow : Window
{
    public PressingDataService.ClientRow Client { get; }
    public string Email => EmailInput.Text.Trim();

    public PortalAccountWindow(PressingDataService.ClientRow client)
    {
        InitializeComponent();
        Client = client;
        ClientNameText.Text = client.FullName;
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var email = new MailAddress(Email).Address;
            if (!string.Equals(email, Email, StringComparison.OrdinalIgnoreCase)) throw new FormatException();
            DialogResult = true;
        }
        catch (FormatException)
        {
            MessageBox.Show(this, "Saisis une adresse e-mail valide.", "E-mail invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
