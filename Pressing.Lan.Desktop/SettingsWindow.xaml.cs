using System.Globalization;
using System.Windows;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre des paramètres du pressing (tarifs, e-mail, sauvegardes, assistant IA, réseau).

/// </summary>

public partial class SettingsWindow : Window
{
    private readonly PressingApiClient _api;

    public SettingsWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var backup = await _api.CreateDatabaseBackupAsync();
            await RefreshBackupOverviewAsync();
            BackupStatusText.Text = $"Sauvegarde créée : {System.IO.Path.Combine(backup.Directory, backup.FileName)}";
        }
        catch (Exception ex)
        {
            BackupStatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Sauvegarde impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void SaveBackupSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(BackupRetentionInput.Text.Trim(), out var retention) || retention < 1 || retention > 365)
        {
            MessageBox.Show(this, "Saisis une durée de conservation entre 1 et 365 jours.", "Valeur invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            var overview = await _api.SaveBackupScheduleAsync(
                BackupEnabledInput.IsChecked == true,
                BackupTimeInput.Text.Trim(),
                retention,
                BackupCatchUpInput.IsChecked == true);
            ApplyBackupOverview(overview);
            MessageBox.Show(this, "La planification de sauvegarde automatique a été enregistrée.", "Sauvegarde configurée", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Planification impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            var s = await _api.LoadPressingSettingsAsync();
            BusinessNameInput.Text = s.BusinessName;
            AddressInput.Text = s.BusinessAddress;
            PhoneInput.Text = s.BusinessPhone;
            CurrencyInput.Text = s.CurrencyCode;
            SurchargeInput.Text = s.ExpressSurcharge.ToString("0.##", CultureInfo.InvariantCulture);
            ExpressEnabledInput.IsChecked = s.ExpressEnabled;
            MultipleDatesInput.IsChecked = s.MultiplePickupDatesEnabled;
            await RefreshBackupOverviewAsync();
            await RefreshEmailStatusAsync();
            await RefreshAiStatusAsync();
            await RefreshLicenseStatusAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Paramètres indisponibles", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task RefreshBackupOverviewAsync()
    {
        try
        {
            ApplyBackupOverview(await _api.LoadBackupOverviewAsync());
        }
        catch (Exception ex)
        {
            BackupStatusText.Text = "Informations de sauvegarde indisponibles : " + ex.Message;
        }
    }

    private void ApplyBackupOverview(BackupOverviewRecord overview)
    {
        BackupEnabledInput.IsChecked = overview.Enabled;
        BackupTimeInput.Text = overview.Time;
        BackupRetentionInput.Text = overview.RetentionDays.ToString(CultureInfo.InvariantCulture);
        BackupCatchUpInput.IsChecked = overview.CatchUpMissed;
        BackupsGrid.ItemsSource = overview.Files;

        var nextText = overview.NextScheduledAt.HasValue
            ? overview.NextScheduledAt.Value.ToString("dd/MM/yyyy à HH:mm")
            : "Désactivée";
        var lastText = overview.LastRunAt.HasValue
            ? $"{overview.LastRunAt.Value:dd/MM/yyyy HH:mm} ({overview.LastStatus ?? "OK"})"
            : (overview.LastStatus ?? "Aucune pour le moment");
        BackupStatusText.Text = $"Dossier : {overview.BackupDirectory}\nDernière : {lastText}\nProchaine : {nextText}";
    }

    private async Task RefreshEmailStatusAsync()
    {
        try
        {
            var status = await _api.LoadEmailServiceStatusAsync();
            EmailServiceStatusText.Text = status.Configured
                ? $"Configuré · expéditeur : {status.Sender} · {status.Server}:{status.Port}"
                : "À configurer · expéditeur : johannguidjol@icloud.com · smtp.mail.me.com:587";
        }
        catch (Exception ex) { EmailServiceStatusText.Text = "Configuration e-mail indisponible : " + ex.Message; }
    }

    private async Task RefreshAiStatusAsync()
    {
        try
        {
            var ai = await _api.LoadAiSettingsAsync();
            OpenRouterModelInput.Text = ai.Model;
            AiServiceStatusText.Text = ai.Configured
                ? $"Configuré · modèle : {ai.Model} · clé : {ai.MaskedKey}"
                : "À configurer · colle ta clé API OpenRouter (openrouter.ai) pour activer l'assistant intelligent.";
        }
        catch (Exception ex) { AiServiceStatusText.Text = "Configuration IA indisponible : " + ex.Message; }
    }

    private async Task RefreshLicenseStatusAsync()
    {
        try
        {
            var lic = await _api.LoadLicenseStatusAsync();
            LicenseSettingsStatusText.Text = lic.IsValid
                ? $"✓ {lic.Message}\nID Machine : {lic.MachineId} · Licence : {lic.LicenseId} · Postes max : {lic.MaxWorkstations}"
                : $"⚠ {lic.Message}\nID Machine : {lic.MachineId}";
        }
        catch (Exception ex) { LicenseSettingsStatusText.Text = "Statut de licence indisponible : " + ex.Message; }
    }

    private async void ManageLicense_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new LicenseActivationWindow(_api) { Owner = this };
        dlg.ShowDialog();
        await RefreshLicenseStatusAsync();
    }

    private async void SaveEmailPassword_Click(object sender, RoutedEventArgs e)
    {
        var password = EmailAppPasswordInput.Password;
        if (string.IsNullOrWhiteSpace(password))
        {
            MessageBox.Show(this, "Saisis le mot de passe spécifique généré dans ton compte Apple.", "Mot de passe manquant", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            await _api.SaveEmailAppPasswordAsync(password);
            EmailAppPasswordInput.Clear();
            await RefreshEmailStatusAsync();
            MessageBox.Show(this, "Le service iCloud est configuré. Tu peux maintenant envoyer les notifications par e-mail.", "E-mail configuré", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Configuration e-mail impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void SaveAiSettings_Click(object sender, RoutedEventArgs e)
    {
        var key = OpenRouterKeyInput.Password;
        var model = OpenRouterModelInput.Text?.Trim();
        try
        {
            await _api.SaveAiSettingsAsync(string.IsNullOrWhiteSpace(key) ? null : key, model);
            OpenRouterKeyInput.Clear();
            await RefreshAiStatusAsync();
            MessageBox.Show(this, "La configuration OpenRouter IA a été enregistrée.", "Assistant IA configuré", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Configuration IA impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(BusinessNameInput.Text) ||
            !decimal.TryParse(SurchargeInput.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) &&
            !decimal.TryParse(SurchargeInput.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount) ||
            amount < 0)
        {
            MessageBox.Show(this, "Saisis le nom du pressing et un supplément valide.", "Valeurs invalides", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var s = new PressingSettingsRecord(
            BusinessNameInput.Text.Trim(),
            AddressInput.Text.Trim(),
            PhoneInput.Text.Trim(),
            string.IsNullOrWhiteSpace(CurrencyInput.Text) ? "FCFA" : CurrencyInput.Text.Trim(),
            amount,
            ExpressEnabledInput.IsChecked == true,
            MultipleDatesInput.IsChecked == true);
        try
        {
            await _api.SavePressingSettingsAsync(s);
            MessageBox.Show(this, "Les paramètres partagés ont été enregistrés.", "Paramètres", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Enregistrement impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentPasswordInput.Password.Length == 0 || NewPasswordInput.Password.Length < 10)
        {
            ChangePasswordStatusText.Text = "Saisis le mot de passe actuel et un nouveau d'au moins 10 caractères.";
            return;
        }
        try
        {
            await _api.ChangePasswordAsync(CurrentPasswordInput.Password, NewPasswordInput.Password);
            CurrentPasswordInput.Clear();
            NewPasswordInput.Clear();
            ChangePasswordStatusText.Text = "Mot de passe modifié avec succès.";
        }
        catch (Exception ex) { ChangePasswordStatusText.Text = ex.Message; }
    }
}
