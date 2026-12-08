using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Pressing.LicenseGenerator;

/// <summary>
/// Fenêtre principale de l'outil interne de génération de licences signées (ECDSA P-256).
/// </summary>
public partial class MainWindow : Window
{
    private readonly ECDsa _privateKey;

    public MainWindow()
    {
        InitializeComponent();
        _privateKey = LicenseSigner.EnsureOrLoadPrivateKey();
        CustomExpiryPicker.SelectedDate = DateTime.Today.AddYears(1);
        KeyStatusText.Text = $"Clé privée ECDSA P-256 prête ({LicenseSigner.VendorPrivateKeyPath}) — NE PAS DISTRIBUER AUX CLIENTS";
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        HistoryGrid.ItemsSource = LicenseSigner.LoadHistory();
    }

    private void DurationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CustomDatePanel is null) return;
        var tag = (DurationCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        CustomDatePanel.Visibility = tag == "-1" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        var customer = CustomerInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(customer))
        {
            MessageBox.Show(this, "Saisis le nom du client / pressing.", "Champ requis", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!int.TryParse(WorkstationsInput.Text.Trim(), out var maxWs) || maxWs < 1)
        {
            MessageBox.Show(this, "Nombre de postes invalide.", "Champ invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DateTime? expiresAt = null;
        var tag = (DurationCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (tag == "-1")
        {
            if (CustomExpiryPicker.SelectedDate is null)
            {
                MessageBox.Show(this, "Choisis une date d'expiration.", "Date requise", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            expiresAt = CustomExpiryPicker.SelectedDate.Value.Date;
        }
        else if (int.TryParse(tag, out var days) && days > 0)
        {
            expiresAt = DateTime.Today.AddDays(days);
        }

        var edition = (EditionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Pro";
        var machine = string.IsNullOrWhiteSpace(MachineInput.Text) ? "*" : MachineInput.Text.Trim().ToUpperInvariant();
        var id = "LIC-" + DateTime.Now.ToString("yyyyMMdd") + "-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var payload = new LicensePayload(id, customer, edition, machine, DateTime.Today, expiresAt, maxWs);
        var key = LicenseSigner.GenerateSignedKey(_privateKey, payload);
        GeneratedKeyBox.Text = key;
        CopyKeyButton.IsEnabled = true;
        SaveLicButton.IsEnabled = true;

        LicenseSigner.SaveToHistory(new IssuedLicenseEntry(id, customer, edition, machine, DateTime.Today, expiresAt, maxWs, key));
        RefreshHistory();
    }

    private void CopyKey_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(GeneratedKeyBox.Text)) return;
        Clipboard.SetText(GeneratedKeyBox.Text);
        MessageBox.Show(this, "Clé de licence copiée dans le presse-papiers.", "Copié", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void SaveLic_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(GeneratedKeyBox.Text)) return;
        var dlg = new SaveFileDialog
        {
            FileName = $"keyce-pressing-{CustomerInput.Text.Trim().Replace(' ', '_')}.lic",
            Filter = "Fichier licence (*.lic)|*.lic|Texte (*.txt)|*.txt"
        };
        if (dlg.ShowDialog(this) == true)
            File.WriteAllText(dlg.FileName, GeneratedKeyBox.Text);
    }

    private void CopyPublicKey_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(LicenseSigner.GetPublicKeySpkiBase64(_privateKey));
        MessageBox.Show(this, "Clé publique SPKI (Base64) copiée.", "Clé publique", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CopySelectedHistory_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryGrid.SelectedItem is not IssuedLicenseEntry entry) return;
        Clipboard.SetText(entry.LicenseKey);
        MessageBox.Show(this, $"Clé {entry.LicenseId} copiée dans le presse-papiers.", "Copié", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    protected override void OnClosed(EventArgs e)
    {
        _privateKey.Dispose();
        base.OnClosed(e);
    }
}
