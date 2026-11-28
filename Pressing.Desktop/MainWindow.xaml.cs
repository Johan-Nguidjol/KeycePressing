using System.Net.Http;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pressing.Core;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class MainWindow : Window
{
    private readonly StaffProfile _profile;
    private readonly PressingDataService _data;
    private PressingDataService.DashboardSnapshot? _snapshot;
    private PressingDataService.ClientRow? _selectedClient;
    private bool _isLoading;

    public MainWindow(StaffProfile profile)
    {
        InitializeComponent();
        _profile = profile;
        _data = new PressingDataService(SupabaseSession.AccessToken
            ?? throw new InvalidOperationException("La session Supabase a expiré. Reconnecte-toi."));

        SignedInName.Text = string.IsNullOrWhiteSpace(profile.FullName) ? profile.Email : profile.FullName;
        SignedInRole.Text = profile.IsAdministrator ? "Administrateur" : "Employé";

        if (profile.IsAdministrator)
        {
            ManageTariffsButton.Visibility = Visibility.Visible;
            CreatePortalAccountButton.Visibility = Visibility.Visible;
            ManageTariffsButton.Visibility = Visibility.Visible;
            AdminCashCard.Visibility = Visibility.Visible;
            AdminUnpaidCard.Visibility = Visibility.Visible;
            AdminCashSummary.Visibility = Visibility.Visible;
            AdminDebtsSummary.Visibility = Visibility.Visible;
            AdminAccountingNavigation.Visibility = Visibility.Visible;
            AdminDebtsNavigation.Visibility = Visibility.Visible;
            AdminReportsNavigation.Visibility = Visibility.Visible;
            AdminUsersNavigation.Visibility = Visibility.Visible;
            AdminSettingsNavigation.Visibility = Visibility.Visible;
        }
        else
        {
            TopMetrics.Columns = 2;
            Grid.SetColumnSpan(TariffCard, 3);
        }

        Loaded += async (_, _) => await LoadDashboardAsync();
    }

    private async Task LoadDashboardAsync()
    {
        if (_isLoading) return;
        _isLoading = true;
        try
        {
            _snapshot = await _data.LoadDashboardAsync(_profile.IsAdministrator);
            BusinessNameBanner.Text = _snapshot.Settings.BusinessName;
            TariffCard.Visibility = _snapshot.Settings.ShowTariffOnHome ? Visibility.Visible : Visibility.Collapsed;
            if (_profile.IsAdministrator)
            {
                var debtVisibility = _snapshot.Settings.DebtTrackingEnabled ? Visibility.Visible : Visibility.Collapsed;
                AdminDebtsNavigation.Visibility = debtVisibility;
                AdminDebtsSummary.Visibility = debtVisibility;
            }
            ClientCountText.Text = _profile.IsAdministrator && _snapshot.Admin is not null
                ? _snapshot.Admin.ClientCount.ToString("N0") : _snapshot.Clients.Count.ToString("N0");
            ActiveOrderCountText.Text = _profile.IsAdministrator && _snapshot.Admin is not null
                ? _snapshot.Admin.ActiveOrderCount.ToString("N0") : _snapshot.ActiveTicketCount.ToString("N0");

            SearchResults.ItemsSource = _snapshot.Clients.Take(5).ToList();
            HistoryItems.ItemsSource = _snapshot.History;
            TariffItems.ItemsSource = _snapshot.Tariffs.Where(x => x.IsActive).ToList();
            DepositedCountText.Text = $"●  Déposé · {_snapshot.StatusCounts["Deposited"]}";
            InProgressCountText.Text = $"●  En traitement · {_snapshot.StatusCounts["InProgress"]}";
            ReadyCountText.Text = $"●  Prêt · {_snapshot.StatusCounts["Ready"]}";
            PickedUpCountText.Text = $"●  Retiré · {_snapshot.StatusCounts["PickedUp"]}";
            ExpressSurchargeText.Text = $"Supplément : {_snapshot.ExpressSurcharge:N0} FCFA";

            if (_profile.IsAdministrator && _snapshot.Admin is not null)
            {
                var cashText = $"{_snapshot.Admin.CashToday:N0} FCFA";
                CashTodayCardText.Text = cashText;
                CashTodaySummaryText.Text = cashText;
                UnpaidCountText.Text = _snapshot.Admin.UnpaidCount.ToString("N0");
                DebtItems.ItemsSource = _snapshot.Admin.Debts.Take(5).ToList();
            }

            if (_selectedClient is not null)
            {
                _selectedClient = _snapshot.Clients.FirstOrDefault(x => x.Id == _selectedClient.Id);
                if (_selectedClient is not null) await ShowClientAsync(_selectedClient);
            }
        }
        catch (HttpRequestException ex)
        {
            MessageBox.Show(this,
                $"Impossible de charger les informations Supabase. Vérifie la connexion et que les scripts database/004_dashboard_functions.sql et database/006_pressing_configuration.sql ont bien été exécutés.\n\nDétail : {ex.Message}",
                "Chargement Supabase", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Chargement du tableau de bord", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _isLoading = false; }
    }

    private async void RefreshDashboard_Click(object sender, RoutedEventArgs e) => await LoadDashboardAsync();

    private async void SaveClient_Click(object sender, RoutedEventArgs e)
    {
        var lastName = ClientLastNameInput.Text.Trim();
        var firstName = ClientFirstNameInput.Text.Trim();
        var phone = ClientPhoneInput.Text.Trim();
        if (lastName.Length == 0 || firstName.Length == 0 || phone.Length == 0)
        {
            MessageBox.Show(this, "Le nom, le prénom et le téléphone sont obligatoires.", "Fiche client incomplète", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            var client = await _data.CreateClientAsync(lastName, firstName, phone, ClientWhatsAppInput.Text);
            ClearClientInputs();
            await LoadDashboardAsync();
            await ShowClientAsync(client);
            MessageBox.Show(this, $"La fiche de {client.FullName} a été enregistrée dans Supabase.", "Client enregistré", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Enregistrement impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void ClearClientForm_Click(object sender, RoutedEventArgs e) => ClearClientInputs();

    private void ClearClientInputs()
    {
        ClientLastNameInput.Clear(); ClientFirstNameInput.Clear(); ClientPhoneInput.Clear(); ClientWhatsAppInput.Clear();
    }

    private async void GlobalSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ClientSearchInput.Text = GlobalSearch.Text;
        await SearchClientsAsync(GlobalSearch.Text);
    }

    private async void ClientSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SearchClientsAsync(ClientSearchInput.Text);
    }

    private async void ClientSearch_Click(object sender, RoutedEventArgs e) => await SearchClientsAsync(ClientSearchInput.Text);

    private async Task SearchClientsAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            SearchResults.ItemsSource = _snapshot?.Clients.Take(5).ToList();
            return;
        }
        try { SearchResults.ItemsSource = await _data.SearchClientsAsync(query); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Recherche impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void SelectClient_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PressingDataService.ClientRow client)
            await ShowClientAsync(client);
    }

    private async Task ShowClientAsync(PressingDataService.ClientRow client)
    {
        _selectedClient = client;
        SelectedClientName.Text = client.FullName;
        try
        {
            var balance = await _data.GetClientBalanceAsync(client.Id);
            SelectedClientBalance.Text = $"{balance.Balance:N0} FCFA";
            SelectedClientBalance.Foreground = balance.Balance > 0
                ? System.Windows.Media.Brushes.Firebrick : System.Windows.Media.Brushes.SeaGreen;
        }
        catch (Exception ex)
        {
            SelectedClientBalance.Text = "Indisponible";
            MessageBox.Show(this, ex.Message, "Solde client", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        var clientTickets = _snapshot?.Tickets.Where(x => x.ClientId == client.Id).OrderByDescending(x => x.CreatedAt).Take(100).ToList() ?? [];
        TicketSelector.ItemsSource = clientTickets;
        TicketSelector.SelectedIndex = clientTickets.Count > 0 ? 0 : -1;
        ViewReceiptButton.IsEnabled = clientTickets.Count > 0;
        if (clientTickets.Count == 0)
        {
            LatestDepositDate.Text = "—";
            LatestPickupDate.Text = "—";
        }
    }

    private void TicketSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TicketSelector.SelectedItem is not PressingDataService.TicketRow ticket || _snapshot is null)
        {
            ViewReceiptButton.IsEnabled = false;
            return;
        }

        ViewReceiptButton.IsEnabled = true;
        var latestItem = _snapshot.Items.Where(x => x.TicketId == ticket.Id).OrderByDescending(x => x.DepositedAt).FirstOrDefault();
        LatestDepositDate.Text = latestItem?.DepositedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "—";
        LatestPickupDate.Text = latestItem?.ExpectedPickupAt.ToLocalTime().ToString("dd/MM/yyyy") ?? "—";
    }

    private async void RefreshBalance_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClient is not null) await ShowClientAsync(_selectedClient);
        else MessageBox.Show(this, "Sélectionne d’abord un client dans les résultats de recherche.", "Aucun client", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void NewOperation_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot is null)
        {
            MessageBox.Show(this, "Les données ne sont pas encore chargées.", "Chargement en cours", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var activeTariffs = _snapshot.Tariffs.Where(x => x.IsActive).ToList();
        if (activeTariffs.Count == 0)
        {
            MessageBox.Show(this, "Ajoute les catégories et leurs prix dans la table pricing_categories de Supabase avant de créer un ticket.", "Tarifs manquants", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new NewOperationWindow(_snapshot.Clients, activeTariffs, _snapshot.ExpressSurcharge,
            _snapshot.Settings.ExpressEnabled, _snapshot.Settings.MultiplePickupDatesEnabled, _selectedClient) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Request is null) return;
        try
        {
            var request = dialog.Request;
            var ticketNumber = await _data.CreateTicketAsync(request.Client.Id, request.IsExpress, request.Items, request.AmountPaid, request.PaymentMethod);
            _selectedClient = request.Client;
            await LoadDashboardAsync();
            await ShowClientAsync(request.Client);
            MessageBox.Show(this, $"Le ticket {ticketNumber} a été enregistré.", "Opération créée", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Création du ticket impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void ManageArticles_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot is null) return;
        var dialog = new ItemStatusWindow(_data, _snapshot, _profile.IsAdministrator) { Owner = this };
        if (dialog.ShowDialog() == true) await LoadDashboardAsync();
    }

    private async void ManageTariffs_Click(object sender, RoutedEventArgs e) => await OpenTariffsAsync();

    private async Task OpenTariffsAsync()
    {
        if (!_profile.IsAdministrator || _snapshot is null) return;
        var dialog = new TariffWindow(_data, _snapshot.Tariffs) { Owner = this };
        if (dialog.ShowDialog() == true) await LoadDashboardAsync();
    }

    private async void ManageSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!_profile.IsAdministrator || _snapshot is null) return;
        var dialog = new SettingsWindow(_data, _snapshot.Settings) { Owner = this };
        if (dialog.ShowDialog() == true) await LoadDashboardAsync();
    }

    private void AboutNavigation_Click(object sender, RoutedEventArgs e)
    {
        var settings = _snapshot?.Settings ?? PressingDataService.SettingsRow.Default;
        new AboutWindow(settings) { Owner = this }.ShowDialog();
    }

    private async void ViewReceipt_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClient is null || _snapshot is null)
        {
            MessageBox.Show(this, "Sélectionne un client et son ticket avant d’ouvrir le reçu.", "Aucun ticket", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (TicketSelector.SelectedItem is not PressingDataService.TicketRow ticket)
        {
            MessageBox.Show(this, "Sélectionne un numéro de ticket dans la liste.", "Ticket non sélectionné", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var receipt = await _data.GetTicketReceiptAsync(ticket.Id);
            var dialog = new SaveFileDialog
            {
                Title = "Enregistrer le reçu PDF",
                Filter = "Document PDF (*.pdf)|*.pdf",
                DefaultExt = ".pdf",
                AddExtension = true,
                FileName = $"Recu-{ticket.TicketNumber}.pdf",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dialog.ShowDialog(this) != true) return;
            await File.WriteAllBytesAsync(dialog.FileName, ReceiptPdfGenerator.Create(receipt));
            Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Ouverture du reçu impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void RecordPayment_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClient is null || _snapshot is null)
        {
            MessageBox.Show(this, "Sélectionne d’abord le client à régler.", "Aucun client", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var tickets = _snapshot.Tickets.Where(x => x.ClientId == _selectedClient.Id).ToList();
        if (tickets.Count == 0)
        {
            MessageBox.Show(this, "Ce client n’a pas encore de ticket.", "Aucun ticket", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var balance = await _data.GetClientBalanceAsync(_selectedClient.Id);
            var dialog = new RecordPaymentWindow(_selectedClient, tickets, balance) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            await _data.RecordPaymentAsync(dialog.TicketId, dialog.Amount, dialog.Method);
            await LoadDashboardAsync();
            if (_selectedClient is not null) await ShowClientAsync(_selectedClient);
            MessageBox.Show(this, "Le paiement a été enregistré.", "Paiement enregistré", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Paiement impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void CreatePortalAccount_Click(object sender, RoutedEventArgs e)
    {
        if (!_profile.IsAdministrator || _selectedClient is null)
        {
            MessageBox.Show(this, "Sélectionne un client avant de créer son accès portail.", "Aucun client", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new PortalAccountWindow(_selectedClient) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var result = await AdminApiClient.CreateClientPortalAccountAsync(
                SupabaseSession.AccessToken!, _selectedClient.Id, dialog.Email);
            if (!result.Succeeded)
            {
                MessageBox.Show(this, result.Message, "Création impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            MessageBox.Show(this,
                $"Compte client créé.\n\nE-mail : {result.Email}\nMot de passe temporaire : {result.TemporaryPassword}\n\nTransmets ces identifiants au client par un canal privé.",
                "Accès portail créé", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Création impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void FocusClientSearch_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ClientManagementWindow(_data) { Owner = this };
        dialog.ShowDialog();
        await LoadDashboardAsync();
    }
    private void FocusHistory_Click(object sender, RoutedEventArgs e) => OpenHistory();
    private void OpenHistory_Click(object sender, RoutedEventArgs e) => OpenHistory();

    private void OpenHistory()
    {
        var dialog = new HistoryWindow(_data) { Owner = this };
        dialog.ShowDialog();
    }
    private async void AccountingNavigation_Click(object sender, RoutedEventArgs e) => await OpenFinanceAsync("cash");
    private async void DebtsNavigation_Click(object sender, RoutedEventArgs e) => await OpenFinanceAsync("debts");
    private async void ReportsNavigation_Click(object sender, RoutedEventArgs e) => await OpenFinanceAsync("reports");

    private async Task OpenFinanceAsync(string initialTab)
    {
        if (!_profile.IsAdministrator || _snapshot?.Admin is null) return;
        var dialog = new FinanceWindow(_data, _snapshot.Admin, initialTab) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.RequestedClientId is Guid clientId)
        {
            var client = _snapshot.Clients.FirstOrDefault(row => row.Id == clientId);
            if (client is not null) await ShowClientAsync(client);
        }
    }
    private async void TariffNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (_profile.IsAdministrator) await OpenTariffsAsync();
        else TariffItems.BringIntoView();
    }

    private async void AdminUsers_Click(object sender, RoutedEventArgs e)
    {
        if (!_profile.IsAdministrator) return;
        var dialog = new EmployeeManagementWindow { Owner = this };
        dialog.ShowDialog();
    }
}
