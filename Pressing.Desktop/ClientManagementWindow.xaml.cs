using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class ClientManagementWindow : Window
{
    private readonly PressingDataService _data;
    private Guid? _editingClientId;
    private bool _isLoading;

    public ClientManagementWindow(PressingDataService data)
    {
        InitializeComponent();
        _data = data;
        Loaded += async (_, _) => await LoadClientsAsync();
    }

    private async Task LoadClientsAsync(Guid? selectClientId = null)
    {
        if (_isLoading) return;
        _isLoading = true;
        ListStatus.Text = "Chargement des fiches clients…";
        try
        {
            var clients = string.IsNullOrWhiteSpace(SearchInput.Text)
                ? await _data.LoadClientsAsync()
                : await _data.SearchClientsAsync(SearchInput.Text.Trim());
            ClientsGrid.ItemsSource = clients;
            ListStatus.Text = $"{clients.Count:N0} client(s) affiché(s).";
            if (selectClientId is Guid id)
            {
                ClientsGrid.SelectedItem = clients.FirstOrDefault(client => client.Id == id);
                ClientsGrid.ScrollIntoView(ClientsGrid.SelectedItem);
            }
            if (ClientsGrid.SelectedItem is null) ResetForm();
        }
        catch (Exception ex)
        {
            ListStatus.Text = "Chargement impossible.";
            MessageBox.Show(this, ex.Message, "Clients indisponibles", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _isLoading = false; }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await LoadClientsAsync();

    private async void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await LoadClientsAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        await LoadClientsAsync();
    }

    private void ClientsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ClientsGrid.SelectedItem is not PressingDataService.ClientRow client)
        {
            if (!_isLoading) ResetForm();
            return;
        }

        _editingClientId = client.Id;
        LastNameInput.Text = client.LastName;
        FirstNameInput.Text = client.FirstName;
        PhoneInput.Text = client.PhoneNumber;
        WhatsAppInput.Text = client.WhatsAppNumber ?? string.Empty;
        FormTitle.Text = $"Modifier la fiche de {client.FullName}";
        FormStatus.Text = $"Client inscrit le {client.CreatedAt.ToLocalTime():dd/MM/yyyy}.";
        DeleteButton.IsEnabled = true;
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        ClientsGrid.SelectedItem = null;
        ResetForm();
        LastNameInput.Focus();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var lastName = LastNameInput.Text.Trim();
        var firstName = FirstNameInput.Text.Trim();
        var phone = PhoneInput.Text.Trim();
        if (lastName.Length == 0 || firstName.Length == 0 || phone.Length == 0)
        {
            MessageBox.Show(this, "Le nom, le prénom et le téléphone sont obligatoires.", "Fiche client incomplète", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            if (_editingClientId is Guid clientId)
            {
                await _data.UpdateClientAsync(clientId, lastName, firstName, phone, WhatsAppInput.Text);
                await LoadClientsAsync(clientId);
                FormStatus.Text = "Les modifications ont été enregistrées.";
            }
            else
            {
                var created = await _data.CreateClientAsync(lastName, firstName, phone, WhatsAppInput.Text);
                SearchInput.Clear();
                await LoadClientsAsync(created.Id);
                FormStatus.Text = "La fiche client a été créée.";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Enregistrement impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingClientId is not Guid clientId || ClientsGrid.SelectedItem is not PressingDataService.ClientRow client) return;
        var answer = MessageBox.Show(this,
            $"Supprimer définitivement la fiche de {client.FullName} ?\n\nLa base refusera la suppression si le client possède des tickets, afin de conserver son historique.",
            "Confirmer la suppression", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            await _data.DeleteClientAsync(clientId);
            ResetForm();
            await LoadClientsAsync();
            FormStatus.Text = "La fiche client a été supprimée.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Suppression impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ResetForm()
    {
        _editingClientId = null;
        LastNameInput.Clear();
        FirstNameInput.Clear();
        PhoneInput.Clear();
        WhatsAppInput.Clear();
        FormTitle.Text = "Nouvelle fiche client";
        FormStatus.Text = string.Empty;
        DeleteButton.IsEnabled = false;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
