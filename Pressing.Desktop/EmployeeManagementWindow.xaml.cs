using System.Windows;
using System.Windows.Controls;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class EmployeeManagementWindow : Window
{
    private List<EmployeeAccount> _employees = [];
    private bool _isLoading;

    public EmployeeManagementWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadEmployeesAsync();
    }

    private async Task LoadEmployeesAsync(Guid? selectId = null)
    {
        if (_isLoading) return;
        var accessToken = SupabaseSession.AccessToken;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            MessageBox.Show(this, "La session est expirée. Reconnecte-toi avec un compte administrateur.", "Session expirée", MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        _isLoading = true;
        ListStatus.Text = "Chargement des comptes employés…";
        try
        {
            _employees = await AdminApiClient.ListEmployeesAsync(accessToken);
            ApplySearch();
            ListStatus.Text = $"{_employees.Count:N0} compte(s) employé(s).";
            if (selectId is Guid id)
            {
                EmployeesGrid.SelectedItem = FilteredEmployees().FirstOrDefault(employee => employee.Id == id);
                if (EmployeesGrid.SelectedItem is not null) EmployeesGrid.ScrollIntoView(EmployeesGrid.SelectedItem);
            }
            if (EmployeesGrid.SelectedItem is null) ClearEditor();
        }
        catch (Exception ex)
        {
            ListStatus.Text = "Chargement impossible.";
            MessageBox.Show(this, ex.Message, "Employés indisponibles", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _isLoading = false; }
    }

    private IEnumerable<EmployeeAccount> FilteredEmployees()
    {
        var query = SearchInput.Text.Trim();
        return query.Length == 0 ? _employees : _employees.Where(employee =>
            employee.FullName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || employee.Email.Contains(query, StringComparison.CurrentCultureIgnoreCase));
    }

    private void ApplySearch()
    {
        EmployeesGrid.ItemsSource = FilteredEmployees().ToList();
        ListStatus.Text = $"{EmployeesGrid.Items.Count:N0} compte(s) affiché(s).";
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading || EmployeesGrid is null) return;
        ApplySearch();
        ClearEditor();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        await LoadEmployeesAsync();
    }

    private void EmployeesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EmployeesGrid.SelectedItem is not EmployeeAccount employee)
        {
            if (!_isLoading) ClearEditor();
            return;
        }

        FormTitle.Text = $"Modifier le compte de {employee.FullName}";
        FullNameInput.Text = employee.FullName;
        EmailInput.Text = employee.Email;
        ActiveCheck.IsChecked = employee.IsActive;
        FullNameInput.IsEnabled = true;
        EmailInput.IsEnabled = true;
        ActiveCheck.IsEnabled = true;
        DeleteButton.IsEnabled = true;
        SaveButton.IsEnabled = true;
        FormStatus.Text = $"Compte créé le {employee.CreatedAtLabel}. Un compte désactivé ne peut plus se connecter.";
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CreateEmployeeWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var accessToken = SupabaseSession.AccessToken;
        if (string.IsNullOrWhiteSpace(accessToken)) return;

        try
        {
            var result = await AdminApiClient.CreateEmployeeAsync(accessToken, dialog.FullName, dialog.Email, dialog.TemporaryPassword);
            MessageBox.Show(this, result.Message, result.Succeeded ? "Compte créé" : "Création impossible",
                MessageBoxButton.OK, result.Succeeded ? MessageBoxImage.Information : MessageBoxImage.Warning);
            if (result.Succeeded) await LoadEmployeesAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Création impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (EmployeesGrid.SelectedItem is not EmployeeAccount employee) return;
        var name = FullNameInput.Text.Trim();
        var email = EmailInput.Text.Trim();
        if (name.Length == 0 || !email.Contains("@", StringComparison.Ordinal))
        {
            MessageBox.Show(this, "Saisis un nom et une adresse e-mail valides.", "Informations incorrectes", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var accessToken = SupabaseSession.AccessToken;
        if (string.IsNullOrWhiteSpace(accessToken)) return;
        try
        {
            var result = await AdminApiClient.UpdateEmployeeAsync(accessToken, employee.Id, name, email, ActiveCheck.IsChecked == true);
            if (!result.Succeeded)
            {
                MessageBox.Show(this, result.Message, "Modification impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            await LoadEmployeesAsync(employee.Id);
            FormStatus.Text = result.Message;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Modification impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (EmployeesGrid.SelectedItem is not EmployeeAccount employee) return;
        var answer = MessageBox.Show(this,
            $"Supprimer définitivement le compte de {employee.FullName} ({employee.Email}) ?\n\nLes tickets, paiements et opérations passés seront conservés, mais ne seront plus attribués à ce compte.",
            "Confirmer la suppression", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        var accessToken = SupabaseSession.AccessToken;
        if (string.IsNullOrWhiteSpace(accessToken)) return;
        try
        {
            var result = await AdminApiClient.DeleteEmployeeAsync(accessToken, employee.Id);
            if (!result.Succeeded)
            {
                MessageBox.Show(this, result.Message, "Suppression impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ClearEditor();
            await LoadEmployeesAsync();
            FormStatus.Text = result.Message;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Suppression impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearEditor()
    {
        FormTitle.Text = "Sélectionne un employé pour modifier son compte";
        FullNameInput.Clear();
        EmailInput.Clear();
        FullNameInput.IsEnabled = false;
        EmailInput.IsEnabled = false;
        ActiveCheck.IsChecked = false;
        ActiveCheck.IsEnabled = false;
        DeleteButton.IsEnabled = false;
        SaveButton.IsEnabled = false;
        FormStatus.Text = string.Empty;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
