using System.Windows;
using System.Windows.Media;
using System.IO;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de connexion des utilisateurs et configuration initiale du premier administrateur.

/// </summary>

public partial class LoginWindow : Window
{
    private PressingApiClient? _api;
    private bool _adminSelectionAvailable;
    private bool _registrationOpen = true;
    private bool _registrationMode;
    private bool _adminAccessMode;
    private bool _licenseValid;
    public LoginWindow()
    {
        InitializeComponent();
        ServerInput.Text = PressingApiClient.LoadServerUrl();
        var savedEmailPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PressingProLan","remembered-email.txt");
        if(File.Exists(savedEmailPath)){EmailInput.Text=File.ReadAllText(savedEmailPath).Trim();RememberCheck.IsChecked=!string.IsNullOrWhiteSpace(EmailInput.Text);}
        Loaded += async (_, _) => await CheckServerAsync();
    }
    private void SaveServer_Click(object sender, RoutedEventArgs e)
    {
        try { _api = new PressingApiClient(ServerInput.Text); PressingApiClient.SaveServerUrl(ServerInput.Text); _ = CheckServerAsync(); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }
    private void UseHttps_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var raw = string.IsNullOrWhiteSpace(ServerInput.Text) ? "http://127.0.0.1:5071" : ServerInput.Text.Trim();
            if (Uri.TryCreate(raw, UriKind.Absolute, out var uri))
                ServerInput.Text = $"https://{uri.Host}:5443";
            _api = new PressingApiClient(ServerInput.Text);
            PressingApiClient.SaveServerUrl(ServerInput.Text);
            _ = CheckServerAsync();
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }
    private async Task CheckServerAsync()
    {
        try
        {
            _api = new PressingApiClient(ServerInput.Text);
            var status = await _api.IsSetupRequiredAsync();
            var lic = await _api.LoadLicenseStatusAsync();
            _licenseValid = lic.IsValid;
            _adminSelectionAvailable = status.Required;
            _registrationOpen = status.RegistrationOpen;
            if (!_registrationOpen && _registrationMode) _registrationMode = false;

            if (lic.IsValid)
            {
                LicenseBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E7F7F0"));
                LicenseBannerText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F5239"));
                LicenseBannerText.Text = lic.ExpiresAt.HasValue
                    ? $"✓ Licence {lic.Edition} ({lic.CustomerName}) · expire le {lic.ExpiresAt.Value:dd/MM/yyyy}"
                    : $"✓ Licence {lic.Edition} perpétuelle ({lic.CustomerName})";
            }
            else
            {
                LicenseBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FDECEF"));
                LicenseBannerText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8D1E2E"));
                LicenseBannerText.Text = $"⚠ Licence requise ({lic.Status}) — Clique sur 🔑 Licence pour activer.";
            }

            StatusText.Text = !lic.IsValid
                ? lic.Message
                : _adminSelectionAvailable
                    ? "Serveur joignable. Après ton inscription, tu pourras demander le rôle d'administrateur s'il n'a pas encore été attribué."
                    : _registrationOpen
                        ? "Serveur joignable. Crée un compte employé ou connecte-toi."
                        : "Serveur joignable. Inscriptions fermées — connecte-toi ou contacte l'administrateur.";
        }
        catch (Exception ex)
        {
            _licenseValid = false;
            LicenseBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF4E5"));
            LicenseBannerText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8A4B08"));
            LicenseBannerText.Text = "Licence non vérifiée (serveur injoignable)";
            StatusText.Text = $"Serveur/base indisponible : {ex.Message}";
        }
        UpdateMode();
    }

    private async void ManageLicense_Click(object sender, RoutedEventArgs e)
    {
        _api ??= new PressingApiClient(ServerInput.Text);
        var dlg = new LicenseActivationWindow(_api) { Owner = this };
        dlg.ShowDialog();
        await CheckServerAsync();
    }
    private void Register_Click(object sender, RoutedEventArgs e)
    {
        if (!_registrationOpen && !_registrationMode) { StatusText.Text = "Les inscriptions sont fermées. Contacte l'administrateur."; return; }
        _registrationMode = !_registrationMode;
        _adminAccessMode = false;
        UpdateMode();
        StatusText.Text = _registrationMode
            ? "Tout utilisateur du réseau local peut créer un compte employé. Le rôle administrateur ne peut être attribué qu'une fois."
            : "Saisis tes identifiants pour te connecter.";
    }
    private void UpdateMode()
    {
        RegistrationPanel.Visibility = _registrationMode ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = _registrationMode ? "Créer un compte employé" : "Accès Administrateur";
        Heading.Visibility = _registrationMode || _adminAccessMode ? Visibility.Visible : Visibility.Collapsed;
        ContinueButton.Content = _registrationMode ? "Créer le compte et se connecter" : _adminAccessMode ? "Se connecter comme administrateur" : "➜   Se connecter";
        ContinueButton.IsEnabled = _licenseValid;
        AdminAccessButton.IsEnabled = _licenseValid;
        RegisterButton.Content = _registrationMode ? "Retour à la connexion" : "Créer un compte employé";
        RegisterButton.IsEnabled = _licenseValid;
        RegisterButton.Visibility = (_registrationMode || _registrationOpen) ? Visibility.Visible : Visibility.Collapsed;
        AdminAccessButton.Content = _adminAccessMode ? "Retour à la connexion" : "⚙   Accès Administrateur";
        AdminAccessButton.Visibility = _registrationMode ? Visibility.Collapsed : Visibility.Visible;
    }
    private void AdminAccess_Click(object sender,RoutedEventArgs e)
    {
        _adminAccessMode=!_adminAccessMode;_registrationMode=false;UpdateMode();
        StatusText.Text=_adminAccessMode?"Connecte-toi avec le compte qui possède le rôle administrateur.":"Connecte-toi avec ton compte employé ou administrateur.";
    }
    private void ForgotPassword_Click(object sender,RoutedEventArgs e)
    {
        MessageBox.Show(this,"La réinitialisation automatique n'est pas encore configurée. Demande à l'administrateur du pressing de réinitialiser ton mot de passe.","Mot de passe oublié",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    private void ServerSettings_Click(object sender,RoutedEventArgs e)
    {
        ServerSettingsPanel.Visibility=ServerSettingsPanel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        if(ServerSettingsPanel.Visibility==Visibility.Visible)ServerSettingsPanel.BringIntoView();
    }
    private async void Continue_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _api = new PressingApiClient(ServerInput.Text);
            PressingApiClient.SaveServerUrl(ServerInput.Text);
            ContinueButton.IsEnabled = false;
            var session = _registrationMode
                ? await _api.RegisterAsync(NameInput.Text, EmailInput.Text, PasswordInput.Password)
                : await _api.LoginAsync(EmailInput.Text, PasswordInput.Password);
            if(_adminAccessMode&&!session.IsAdmin){StatusText.Text="Ce compte n'a pas le rôle administrateur.";return;}
            var savedEmailPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PressingProLan","remembered-email.txt");
            if(RememberCheck.IsChecked==true){Directory.CreateDirectory(Path.GetDirectoryName(savedEmailPath)!);File.WriteAllText(savedEmailPath,EmailInput.Text.Trim());}
            else if(File.Exists(savedEmailPath))File.Delete(savedEmailPath);
            var main = new MainWindow(_api, session) { Owner = this };
            main.Show();
            Hide();
            main.Closed += (_, _) => Close();
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally { ContinueButton.IsEnabled = true; }
    }
}
