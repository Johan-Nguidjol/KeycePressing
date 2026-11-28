using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class SettingsWindow : Window
{
    private readonly PressingDataService _data;
    private PressingDataService.SettingsRow _initialSettings;

    public SettingsWindow(PressingDataService data, PressingDataService.SettingsRow settings)
    {
        InitializeComponent();
        _data = data;
        _initialSettings = settings;
        ApplySettings(settings);
    }

    private void ApplySettings(PressingDataService.SettingsRow settings)
    {
        BusinessNameInput.Text = settings.BusinessName;
        BusinessAddressInput.Text = settings.BusinessAddress;
        BusinessPhoneInput.Text = settings.BusinessPhone;
        BusinessEmailInput.Text = settings.BusinessEmail;
        CurrencyText.Text = settings.CurrencyCode.Trim() == "XAF" ? "FCFA (XAF)" : settings.CurrencyCode.Trim();
        ExpressEnabledCheck.IsChecked = settings.ExpressEnabled;
        MultiplePickupDatesCheck.IsChecked = settings.MultiplePickupDatesEnabled;
        ShowTariffsCheck.IsChecked = settings.ShowTariffOnHome;
        DebtTrackingCheck.IsChecked = settings.DebtTrackingEnabled;
        SurchargeInput.Text = settings.ExpressSurcharge.ToString("0.##", CultureInfo.InvariantCulture);
        AboutCompanyText.Text = settings.BusinessName;
        BusinessNameInput.TextChanged -= BusinessNameInput_TextChanged;
        BusinessNameInput.TextChanged += BusinessNameInput_TextChanged;
    }

    private void BusinessNameInput_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => AboutCompanyText.Text = BusinessNameInput.Text;

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Recharger les paramètres Supabase et remplacer les changements non enregistrés ?", "Actualiser les paramètres", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        try
        {
            SaveStatus.Text = "Actualisation…";
            _initialSettings = await _data.LoadPressingSettingsAsync();
            ApplySettings(_initialSettings);
            SaveStatus.Text = "Paramètres rechargés depuis Supabase.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Actualisation impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var businessName = BusinessNameInput.Text.Trim();
        if (businessName.Length == 0)
        {
            MessageBox.Show(this, "Le nom de l’entreprise est obligatoire.", "Paramètre incomplet", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!string.IsNullOrWhiteSpace(BusinessEmailInput.Text)
            && !BusinessEmailInput.Text.Contains("@", StringComparison.Ordinal))
        {
            MessageBox.Show(this, "Saisis une adresse e-mail valide ou laisse le champ vide.", "Adresse e-mail invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if ((!decimal.TryParse(SurchargeInput.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount)
                && !decimal.TryParse(SurchargeInput.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
            || amount < 0)
        {
            MessageBox.Show(this, "Le supplément express doit être un montant valide, égal ou supérieur à zéro.", "Valeur incorrecte", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var settings = _initialSettings with
        {
            BusinessName = businessName,
            BusinessAddress = BusinessAddressInput.Text.Trim(),
            BusinessPhone = BusinessPhoneInput.Text.Trim(),
            BusinessEmail = BusinessEmailInput.Text.Trim(),
            ExpressSurcharge = amount,
            ExpressEnabled = ExpressEnabledCheck.IsChecked == true,
            MultiplePickupDatesEnabled = MultiplePickupDatesCheck.IsChecked == true,
            ShowTariffOnHome = ShowTariffsCheck.IsChecked == true,
            DebtTrackingEnabled = DebtTrackingCheck.IsChecked == true
        };

        try
        {
            await _data.SavePressingSettingsAsync(settings);
            SaveStatus.Text = "Paramètres enregistrés et partagés avec les autres postes.";
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Enregistrement impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Exporter une sauvegarde des données",
            Filter = "Sauvegarde JSON (*.json)|*.json",
            DefaultExt = ".json",
            AddExtension = true,
            FileName = $"PressingPro-sauvegarde-{DateTime.Now:yyyyMMdd-HHmm}.json",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            SaveStatus.Text = "Préparation de la sauvegarde…";
            var backup = await _data.ExportDataBackupAsync();
            await File.WriteAllBytesAsync(dialog.FileName, backup);
            SaveStatus.Text = $"Sauvegarde exportée : {new FileInfo(dialog.FileName).Length:N0} octets.";
            MessageBox.Show(this, "La copie JSON a été créée dans le dossier choisi. Elle contient les données clients et les paiements; conserve-la dans un emplacement privé.", "Export terminé", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SaveStatus.Text = "L’export a échoué.";
            MessageBox.Show(this, ex.Message, "Export impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Guide_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "Guide rapide\n\n1. Crée ou recherche une fiche dans Clients.\n2. Utilise Nouvelle opération pour saisir un ticket et ses articles.\n3. Mets à jour les articles depuis Gestion des articles.\n4. Sélectionne un client pour consulter son solde, encaisser ou ouvrir un reçu PDF.\n5. L’historique, la caisse, les impayés et les rapports sont accessibles dans le menu.",
            "Guide d’utilisation", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow(CurrentSettings()) { Owner = this }.ShowDialog();

    private PressingDataService.SettingsRow CurrentSettings() => _initialSettings with
    {
        BusinessName = BusinessNameInput.Text.Trim(),
        BusinessAddress = BusinessAddressInput.Text.Trim(),
        BusinessPhone = BusinessPhoneInput.Text.Trim(),
        BusinessEmail = BusinessEmailInput.Text.Trim()
    };

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
