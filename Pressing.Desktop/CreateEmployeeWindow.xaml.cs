using System.Net.Mail;
using System.Windows;

namespace Pressing.Desktop;

public partial class CreateEmployeeWindow : Window
{
    public string FullName => FullNameInput.Text.Trim();
    public string Email => EmailInput.Text.Trim();
    public string TemporaryPassword => PasswordInput.Password;

    public CreateEmployeeWindow()
    {
        InitializeComponent();
    }

    private void CreateButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(FullName))
        {
            ShowError("Veuillez saisir le nom complet de l’employé.");
            return;
        }

        if (!IsValidEmail(Email))
        {
            ShowError("Veuillez saisir une adresse e-mail valide.");
            return;
        }

        if (TemporaryPassword.Length < 8)
        {
            ShowError("Le mot de passe temporaire doit contenir au moins 8 caractères.");
            return;
        }

        DialogResult = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ShowError(string message) => MessageBox.Show(
        this, message, "Informations incomplètes", MessageBoxButton.OK, MessageBoxImage.Information);

    private static bool IsValidEmail(string email)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(email) && new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
