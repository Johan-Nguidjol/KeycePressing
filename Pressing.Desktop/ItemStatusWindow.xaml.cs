using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class ItemStatusWindow : Window
{
    private readonly PressingDataService _data;
    private readonly bool _isAdmin;
    private readonly ObservableCollection<ItemStatusRow> _rows;
    private readonly StatusOption[] _statusOptions =
    [
        new("Deposited", "Déposé"), new("InProgress", "En traitement"),
        new("Ready", "Prêt"), new("PickedUp", "Retiré")
    ];

    public ItemStatusWindow(PressingDataService data, PressingDataService.DashboardSnapshot snapshot, bool isAdmin)
    {
        InitializeComponent();
        _data = data;
        _isAdmin = isAdmin;
        _rows = new ObservableCollection<ItemStatusRow>();
        StatusColumn.ItemsSource = _statusOptions;
        ItemsGrid.ItemsSource = _rows;
        PopulateRows(snapshot);
        StatusMessage.Text = $"{_rows.Count} article(s)";
    }

    private void PopulateRows(PressingDataService.DashboardSnapshot snapshot)
    {
        _rows.Clear();
        var tickets = snapshot.Tickets.ToDictionary(x => x.Id);
        var clients = snapshot.Clients.ToDictionary(x => x.Id);
        foreach (var item in snapshot.Items.Select(item =>
        {
            tickets.TryGetValue(item.TicketId, out var ticket);
            PressingDataService.ClientRow? client = null;
            if (ticket is not null) clients.TryGetValue(ticket.ClientId, out client);
            return new ItemStatusRow(item.Id, ticket?.TicketNumber ?? "—", client?.FullName ?? "Client", item.Category,
                item.ExpectedPickupAt.LocalDateTime, item.Status);
        })) _rows.Add(item);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Any(row => row.Status != row.OriginalStatus)
            && MessageBox.Show(this, "Les changements non enregistrés seront perdus. Continuer ?", "Actualiser les articles", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        try
        {
            StatusMessage.Text = "Actualisation…";
            var snapshot = await _data.LoadDashboardAsync(_isAdmin);
            PopulateRows(snapshot);
            StatusMessage.Text = $"{_rows.Count} article(s) actualisé(s).";
        }
        catch (Exception ex)
        {
            StatusMessage.Text = "Actualisation impossible.";
            MessageBox.Show(this, ex.Message, "Actualisation impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        ItemsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        ItemsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var changed = _rows.Where(x => x.Status != x.OriginalStatus).ToArray();
        try
        {
            foreach (var row in changed)
            {
                await _data.UpdateItemStatusAsync(row.Id, row.Status);
                row.OriginalStatus = row.Status;
            }
            StatusMessage.Text = changed.Length == 0 ? "Aucun changement à enregistrer." : $"{changed.Length} statut(s) enregistré(s).";
            if (changed.Length > 0) DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Enregistrement impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    public sealed record StatusOption(string Code, string Label);

    public sealed class ItemStatusRow : INotifyPropertyChanged
    {
        private string _status;
        public ItemStatusRow(Guid id, string ticketNumber, string clientName, string category, DateTime expectedPickupAt, string status)
        {
            Id = id; TicketNumber = ticketNumber; ClientName = clientName; Category = category;
            ExpectedPickupAt = expectedPickupAt; _status = status; OriginalStatus = status;
        }
        public Guid Id { get; }
        public string TicketNumber { get; }
        public string ClientName { get; }
        public string Category { get; }
        public DateTime ExpectedPickupAt { get; }
        public string OriginalStatus { get; set; }
        public string Status { get => _status; set { if (_status == value) return; _status = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
