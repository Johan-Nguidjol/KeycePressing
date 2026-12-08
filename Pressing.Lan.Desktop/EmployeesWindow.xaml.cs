using System.Windows;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre d'administration des comptes employés et de leurs rôles.

/// </summary>

public partial class EmployeesWindow : Window
{
    private readonly PressingApiClient _api;
    private EmployeeRecord? _selected;

    public EmployeesWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try { EmployeesGrid.ItemsSource = await _api.LoadEmployeesAsync(); StatusText.Text = ""; }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void EmployeesGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        _selected = EmployeesGrid.SelectedItem as EmployeeRecord;
        if (_selected is null) return;
        NameInput.Text = _selected.FullName;
        EmailInput.Text = _selected.Email;
        bool isEmployee = _selected.Role == "employee";
        DeactivateButton.IsEnabled = isEmployee && _selected.IsActive;
        ReactivateButton.IsEnabled = isEmployee && !_selected.IsActive;
        ResetPasswordButton.IsEnabled = isEmployee;
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameInput.Text) || string.IsNullOrWhiteSpace(EmailInput.Text) || PasswordInput.Password.Length < 10)
        {
            MessageBox.Show(this, "Renseigne le nom, l'e-mail et un mot de passe d'au moins 10 caractères.", "Informations manquantes", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try { await _api.CreateEmployeeAsync(EmailInput.Text.Trim(), NameInput.Text.Trim(), PasswordInput.Password); PasswordInput.Clear(); await LoadAsync(); StatusText.Text = "Compte employé créé."; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Création impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _selected.Role != "employee") { MessageBox.Show(this, "Sélectionne un compte employé.", "Compte requis", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        try { await _api.UpdateEmployeeAsync(_selected.Id, EmailInput.Text.Trim(), NameInput.Text.Trim()); await LoadAsync(); StatusText.Text = "Coordonnées mises à jour."; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Modification impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void Deactivate_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _selected.Role != "employee" || !_selected.IsActive) return;
        if (MessageBox.Show(this, "Désactiver l'accès de " + _selected.FullName + " ? Son historique sera conservé.", "Désactivation", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { await _api.DeactivateEmployeeAsync(_selected.Id); await LoadAsync(); StatusText.Text = "Compte désactivé; l'historique a été conservé."; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Désactivation impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void Reactivate_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _selected.IsActive) return;
        if (MessageBox.Show(this, "Réactiver le compte de " + _selected.FullName + " ?", "Réactivation", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { await _api.ReactivateEmployeeAsync(_selected.Id); await LoadAsync(); StatusText.Text = "Compte réactivé."; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Réactivation impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void ResetPassword_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _selected.Role != "employee") return;
        var dlg = new ResetPasswordDialog(_selected.FullName) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        try { await _api.ResetEmployeePasswordAsync(_selected.Id, dlg.NewPassword); StatusText.Text = "Mot de passe réinitialisé et sessions révoquées."; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Réinitialisation impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
