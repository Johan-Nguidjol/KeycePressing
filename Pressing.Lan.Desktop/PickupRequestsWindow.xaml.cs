using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de gestion des demandes de ramassage à domicile reçues depuis le web.

/// </summary>

public partial class PickupRequestsWindow : Window
{
    private readonly PressingApiClient _api;
    private PickupRequestRecord? _selected;
    private bool _loaded;

    public PickupRequestsWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        ExpectedPickupDate.SelectedDate = DateTime.Today.AddDays(2);
        Loaded += async (_, _) =>
        {
            _loaded = true;
            await LoadAsync();
        };
    }

    private string? CurrentFilter => (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();

    private async Task LoadAsync()
    {
        try
        {
            var filter = string.IsNullOrWhiteSpace(CurrentFilter) ? null : CurrentFilter;
            RequestsGrid.ItemsSource = await _api.LoadPickupRequestsAsync(filter);
            StatusText.Text = "";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void StatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded) await LoadAsync();
    }

    private void OpenPortal_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_api.ServerUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Ouverture impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RequestsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selected = RequestsGrid.SelectedItem as PickupRequestRecord;
        if (_selected is null)
        {
            SelectedHeaderText.Text = "Sélectionne une demande à gauche";
            CustomerInfoText.Text = "—";
            AddressInfoText.Text = "Adresse : —";
            NotesInfoText.Text = "";
            RequestItemsGrid.ItemsSource = null;
            ScheduleButton.IsEnabled = PickedUpButton.IsEnabled = CancelButton.IsEnabled = ConvertButton.IsEnabled = WhatsAppButton.IsEnabled = false;
            return;
        }

        SelectedHeaderText.Text = $"{_selected.RequestCode} · {_selected.DisplayStatus}" +
                                  (_selected.TicketNumber is not null ? $" ({_selected.TicketNumber})" : "");
        CustomerInfoText.Text = $"{_selected.CustomerName} · Tél : {_selected.PhoneNumber}" +
                                (string.IsNullOrWhiteSpace(_selected.WhatsAppNumber) ? "" : $" · WA : {_selected.WhatsAppNumber}") +
                                (string.IsNullOrWhiteSpace(_selected.Email) ? "" : $" · {_selected.Email}");
        AddressInfoText.Text = $"📍 {_selected.PickupAddress} · Passage souhaité : {_selected.PreferredPickupAt:dd/MM/yyyy HH:mm}" +
                               (_selected.IsExpress ? " · EXPRESS" : "");
        NotesInfoText.Text = string.IsNullOrWhiteSpace(_selected.Notes) ? "" : "Instructions : " + _selected.Notes;
        CourierInput.Text = _selected.AssignedCourier ?? "";
        RequestItemsGrid.ItemsSource = _selected.Items;
        ExpectedPickupDate.SelectedDate = DateTime.Today.AddDays(_selected.IsExpress ? 1 : 2);

        bool editable = _selected.Status is not ("ConvertedToTicket" or "Cancelled");
        ScheduleButton.IsEnabled = editable;
        PickedUpButton.IsEnabled = editable;
        CancelButton.IsEnabled = editable;
        ConvertButton.IsEnabled = editable;
        WhatsAppButton.IsEnabled = true;
    }

    private async void Schedule_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        await UpdatePickupStatusAsync("Scheduled", "Ramassage planifié.");
    }

    private async void PickedUp_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        await UpdatePickupStatusAsync("PickedUpByCourier", "Marqué comme ramassé par le livreur.");
    }

    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        if (MessageBox.Show(this, $"Annuler la demande {_selected.RequestCode} ?", "Confirmation", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        await UpdatePickupStatusAsync("Cancelled", "Demande annulée.");
    }

    private async Task UpdatePickupStatusAsync(string status, string successMessage)
    {
        if (_selected is null) return;
        try
        {
            var courier = string.IsNullOrWhiteSpace(CourierInput.Text) ? null : CourierInput.Text.Trim();
            await _api.UpdatePickupStatusAsync(_selected.Id, status, courier);
            await LoadAsync();
            StatusText.Text = successMessage;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Mise à jour impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void WhatsApp_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        var raw = string.IsNullOrWhiteSpace(_selected.WhatsAppNumber) ? _selected.PhoneNumber : _selected.WhatsAppNumber;
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length < 8 || digits.Length > 15)
        {
            MessageBox.Show(this, "Numéro WhatsApp invalide.", "WhatsApp", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var courierInfo = string.IsNullOrWhiteSpace(CourierInput.Text)
            ? "Notre livreur va passer récupérer votre linge."
            : $"Notre livreur ({CourierInput.Text.Trim()}) va passer récupérer votre linge.";
        var trackingUrl = $"{_api.ServerUrl}/?code={Uri.EscapeDataString(_selected.RequestCode)}";
        var msg = $"Bonjour {_selected.CustomerName}, concernant votre commande {_selected.RequestCode} : {courierInfo} Suivez l'avancement ici : {trackingUrl}";
        Process.Start(new ProcessStartInfo($"https://wa.me/{digits}?text={Uri.EscapeDataString(msg)}") { UseShellExecute = true });
    }

    private async void ConvertToTicket_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        if (!decimal.TryParse(AdvanceInput.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var advance) &&
            !decimal.TryParse(AdvanceInput.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out advance) ||
            advance < 0)
        {
            MessageBox.Show(this, "Saisis un acompte valide (0 ou plus).", "Montant invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var method = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        var expected = ExpectedPickupDate.SelectedDate ?? DateTime.Today.AddDays(2);

        try
        {
            ConvertButton.IsEnabled = false;
            var res = await _api.ConvertPickupToTicketAsync(_selected.Id, advance, method, expected);
            var msg = $"Demande {_selected.RequestCode} convertie en ticket officiel {res.TicketNumber}.\nTotal : {res.Total:N0} FCFA.";
            try
            {
                var docs = await TicketDocumentService.SaveBothAsync(_api, res.TicketId);
                msg += $"\n\nPDF : {docs.PdfPath}\nWord : {docs.WordPath}";
            }
            catch (Exception docEx)
            {
                msg += $"\n\nTicket créé, mais reçu non généré : {docEx.Message}";
            }
            MessageBox.Show(this, msg, "Ticket créé", MessageBoxButton.OK, MessageBoxImage.Information);
            AdvanceInput.Text = "0";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Conversion impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
            ConvertButton.IsEnabled = true;
        }
    }
}
