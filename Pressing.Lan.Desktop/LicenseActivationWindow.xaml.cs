using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre d'activation et de vérification de la licence logicielle.

/// </summary>

public partial class LicenseActivationWindow : Window
{
    private readonly PressingApiClient _api;
    public LicenseStatusRecord? LatestStatus { get; private set; }

    public LicenseActivationWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) => await LoadStatusAsync();
    }

    private async Task LoadStatusAsync()
    {
        try
        {
            var status = await _api.LoadLicenseStatusAsync();
            ApplyStatus(status);
        }
        catch (Exception ex)
        {
            StatusHeadline.Text = "Impossible de joindre le serveur de licences";
            StatusDetails.Text = ex.Message;
        }
    }

    private void ApplyStatus(LicenseStatusRecord status)
    {
        LatestStatus = status;
        MachineIdBox.Text = status.MachineId;

        if (status.IsValid)
        {
            StatusBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E7F7F0"));
            StatusHeadline.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F5239"));
            StatusHeadline.Text = $"✓ Licence {status.Edition} active ({status.LicenseId})";
            var exp = status.ExpiresAt.HasValue
                ? $"Expire le {status.ExpiresAt.Value:dd/MM/yyyy} ({status.DaysRemaining} j restants)"
                : "Licence perpétuelle (sans expiration)";
            StatusDetails.Text = $"Titulaire : {status.CustomerName} · Postes max : {status.MaxWorkstations}\n{exp}";
        }
        else
        {
            StatusBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FDECEF"));
            StatusHeadline.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8D1E2E"));
            StatusHeadline.Text = $"⚠ Licence non active ({status.Status})";
            StatusDetails.Text = status.Message;
        }
    }

    private void CopyMachineId_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(MachineIdBox.Text)) return;
        Clipboard.SetText(MachineIdBox.Text);
        ActionMessageText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F5239"));
        ActionMessageText.Text = "ID Machine copié.";
    }

    private void ImportFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Sélectionner un fichier de licence (.lic)",
            Filter = "Fichiers licence (*.lic;*.txt)|*.lic;*.txt|Tous les fichiers (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            LicenseKeyInput.Text = File.ReadAllText(dlg.FileName).Trim();
    }

    private async void Activate_Click(object sender, RoutedEventArgs e)
    {
        var key = LicenseKeyInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            ActionMessageText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A33C4C"));
            ActionMessageText.Text = "Collez une clé de licence KP1-... avant d'activer.";
            return;
        }

        ActivateButton.IsEnabled = false;
        ActivateButton.Content = "Validation…";
        ActionMessageText.Text = "";
        try
        {
            var status = await _api.ActivateLicenseAsync(key);
            ApplyStatus(status);
            MessageBox.Show(this, status.Message, "Licence activée", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ActionMessageText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A33C4C"));
            ActionMessageText.Text = ex.Message;
        }
        finally
        {
            ActivateButton.IsEnabled = true;
            ActivateButton.Content = "🔑 Activer la licence";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
