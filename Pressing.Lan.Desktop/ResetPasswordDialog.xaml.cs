using System.Windows;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Boîte de dialogue de réinitialisation du mot de passe d'un employé.

/// </summary>

public partial class ResetPasswordDialog : Window
{
    public string NewPassword => PasswordInput.Password;
    private readonly string _employeeName;

    public ResetPasswordDialog(string employeeName)
    {
        InitializeComponent();
        _employeeName = employeeName;
        TitleText.Text = $"Nouveau mot de passe pour {employeeName}";
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (PasswordInput.Password.Length < 10)
        {
            MessageBox.Show(this, "Le mot de passe doit contenir au moins 10 caractères.", "Mot de passe trop court", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
