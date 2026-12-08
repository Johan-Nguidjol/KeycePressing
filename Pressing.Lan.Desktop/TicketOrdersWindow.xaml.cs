using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de consultation et de gestion détaillée des commandes/tickets.

/// </summary>

public partial class TicketOrdersWindow : Window
{
    private readonly PressingApiClient _api;
    private List<ItemStatusRecord> _allItems = [];
    private List<TicketSummary> _tickets = [];

    public TicketOrdersWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        CancelTicketButton.Visibility = _api.Session?.IsAdmin == true ? Visibility.Visible : Visibility.Collapsed;
        Loaded += async (_, _) =>
        {
            try { _allItems = await _api.LoadItemsAsync(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Articles indisponibles", MessageBoxButton.OK, MessageBoxImage.Warning); }
            await LoadAsync();
            QueryInput.Focus();
        };
    }

    private string? SelectedStatus => (StatusFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString();

    private async Task LoadAsync()
    {
        try
        {
            _tickets = await _api.LoadTicketsAsync(QueryInput.Text, SelectedStatus, FromDate.SelectedDate, ToDate.SelectedDate);
            TicketsGrid.ItemsSource = _tickets;
            if (_tickets.Count == 1) TicketsGrid.SelectedIndex = 0;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Commandes indisponibles", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void QueryInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await LoadAsync();
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _allItems = await _api.LoadItemsAsync();
        await LoadAsync();
    }

    private void TicketsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TicketsGrid.SelectedItem is not TicketSummary ticket)
        {
            ItemsGrid.ItemsSource = null;
            SelectedTicketText.Text = "Sélectionne un ticket pour afficher ses articles.";
            TicketNotesText.Text = "";
            return;
        }
        var items = _allItems.Where(x => x.TicketId == ticket.Id).ToList();
        ItemsGrid.ItemsSource = items;
        SelectedTicketText.Text = $"{ticket.TicketNumber} · {ticket.ClientName} · {ticket.ItemCount} article(s) · reste dû {ticket.BalanceText}";
        TicketNotesText.Text = string.IsNullOrWhiteSpace(ticket.Notes) ? "Aucune observation." : "Observations : " + ticket.Notes;
    }

    private void ManageStatus_Click(object sender, RoutedEventArgs e)
    {
        var win = new ItemStatusWindow(_api);
        win.Closed += async (_, _) => await RefreshAfterStatusAsync();
        win.Show();
    }

    private async void OpenPdf_Click(object sender, RoutedEventArgs e)
    {
        if (TicketsGrid.SelectedItem is not TicketSummary ticket)
        {
            MessageBox.Show(this, "Sélectionne un ticket.", "Ticket requis", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var path = await TicketDocumentService.SavePdfAsync(_api, ticket.Id);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export PDF impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void ExportWord_Click(object sender, RoutedEventArgs e)
    {
        if (TicketsGrid.SelectedItem is not TicketSummary ticket)
        {
            MessageBox.Show(this, "Sélectionne un ticket à exporter.", "Ticket requis", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var path = await TicketDocumentService.SaveWordAsync(_api, ticket.Id);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export Word impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void MarkTicketReady_Click(object sender, RoutedEventArgs e)
    {
        if (TicketsGrid.SelectedItem is not TicketSummary ticket)
        {
            MessageBox.Show(this, "Sélectionne un ticket.", "Ticket requis", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var res = await _api.MarkTicketReadyAsync(ticket.Id);
            await RefreshAfterStatusAsync();
            var info = res.AutoEmailSent
                ? "\n✓ " + (res.AutoEmailInfo ?? "Alerte e-mail envoyée.")
                : !string.IsNullOrWhiteSpace(res.AutoEmailInfo) ? "\nℹ " + res.AutoEmailInfo : "";
            MessageBox.Show(this, $"Le ticket {ticket.TicketNumber} est marqué Prêt.{info}", "Statut mis à jour", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Action impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void MarkPickedUp_Click(object sender, RoutedEventArgs e)
    {
        if (TicketsGrid.SelectedItem is not TicketSummary ticket)
        {
            MessageBox.Show(this, "Sélectionne un ticket.", "Ticket requis", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            if (ticket.Balance > 0)
            {
                var choice = MessageBox.Show(this,
                    $"Ce ticket a encore un solde impayé de {ticket.BalanceText}.\n\nOui : encaisser {ticket.BalanceText} maintenant en espèces et marquer Retiré\nNon : marquer Retiré sans encaisser\nAnnuler : revenir en arrière",
                    "Solde impayé détecté",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning);
                if (choice == MessageBoxResult.Cancel) return;
                if (choice == MessageBoxResult.Yes)
                {
                    await _api.CollectPaymentAsync(ticket.Id, ticket.Balance, "Cash");
                    await _api.MarkTicketPickedUpAsync(ticket.Id, force: false);
                }
                else
                {
                    await _api.MarkTicketPickedUpAsync(ticket.Id, force: true);
                }
            }
            else
            {
                await _api.MarkTicketPickedUpAsync(ticket.Id, force: false);
            }

            await RefreshAfterStatusAsync();
            MessageBox.Show(this, $"Le ticket {ticket.TicketNumber} est marqué Retiré.", "Retrait confirmé", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Action impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void CancelTicket_Click(object sender, RoutedEventArgs e)
    {
        if (TicketsGrid.SelectedItem is not TicketSummary ticket)
        {
            MessageBox.Show(this, "Sélectionne un ticket à annuler.", "Ticket requis", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, $"Supprimer définitivement le ticket {ticket.TicketNumber} de {ticket.ClientName} ?", "Annulation de ticket", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        try
        {
            await _api.DeleteTicketAsync(ticket.Id);
            await RefreshAfterStatusAsync();
            MessageBox.Show(this, $"Ticket {ticket.TicketNumber} annulé.", "Ticket supprimé", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Annulation impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_tickets.Count == 0)
        {
            MessageBox.Show(this, "Aucune commande à exporter.", "Export CSV", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PressingPro", "Exports");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"commandes-{DateTime.Now:yyyyMMdd-HHmm}.csv");
        var sb = new StringBuilder();
        sb.AppendLine("Ticket;Client;Date depot;Retrait prevu;Articles;Total;Paye;Reste du;Statuts");
        foreach (var t in _tickets)
        {
            sb.AppendLine($"{Csv(t.TicketNumber)};{Csv(t.ClientName)};{t.CreatedAt:yyyy-MM-dd HH:mm};{t.ExpectedPickupAt:yyyy-MM-dd};{t.ItemCount};{t.Total:0.##};{t.Paid:0.##};{t.Balance:0.##};{Csv(t.DisplayStatuses)}");
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        if (MessageBox.Show(this, $"Export CSV créé :\n{path}\n\nOuvrir le fichier maintenant ?", "Export CSV", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private static string Csv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";

    private async Task RefreshAfterStatusAsync()
    {
        _allItems = await _api.LoadItemsAsync();
        await LoadAsync();
    }
}
