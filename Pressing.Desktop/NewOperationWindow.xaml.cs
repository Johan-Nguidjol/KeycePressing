using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class NewOperationWindow : Window
{
    private readonly decimal _expressSurcharge;
    private readonly bool _expressEnabled;
    private readonly bool _multiplePickupDatesEnabled;
    private readonly ObservableCollection<TicketItemDraft> _items = [];
    public NewOperationRequest? Request { get; private set; }

    public NewOperationWindow(
        IReadOnlyList<PressingDataService.ClientRow> clients,
        IReadOnlyList<PressingDataService.TariffRow> tariffs,
        decimal expressSurcharge,
        bool expressEnabled,
        bool multiplePickupDatesEnabled,
        PressingDataService.ClientRow? selectedClient)
    {
        InitializeComponent();
        _expressSurcharge = expressSurcharge;
        _expressEnabled = expressEnabled;
        _multiplePickupDatesEnabled = multiplePickupDatesEnabled;
        ClientCombo.ItemsSource = clients;
        if (selectedClient is not null)
            ClientCombo.SelectedItem = clients.FirstOrDefault(x => x.Id == selectedClient.Id);
        if (ClientCombo.SelectedItem is null && clients.Count > 0)
            ClientCombo.SelectedIndex = 0;
        CategoryCombo.ItemsSource = tariffs;
        if (tariffs.Count > 0) CategoryCombo.SelectedIndex = 0;
        ItemsGrid.ItemsSource = _items;
        PickupDate.SelectedDate = DateTime.Today.AddDays(2);
        ExpressCheck.IsEnabled = _expressEnabled;
        if (!_expressEnabled) ExpressCheck.IsChecked = false;
        SubtitleText.Text = _multiplePickupDatesEnabled
            ? "Les articles d’un même ticket peuvent avoir des dates de retrait différentes."
            : "Tous les articles de ce ticket auront la même date de retrait.";
        SurchargeText.Text = $"Supplément express : {_expressSurcharge:N0} FCFA (appliqué une fois par ticket)";
        UpdateTotal();
    }

    private void CategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoryCombo.SelectedItem is PressingDataService.TariffRow tariff)
            PriceInput.Text = tariff.Price.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryCombo.SelectedItem is not PressingDataService.TariffRow tariff)
        {
            MessageBox.Show(this, "Ajoute d’abord les tarifs dans Supabase.", "Aucun tarif", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryReadMoney(PriceInput.Text, out var price) || price < 0)
        {
            MessageBox.Show(this, "Saisis un prix valide.", "Prix incorrect", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (PickupDate.SelectedDate is null)
        {
            MessageBox.Show(this, "Choisis une date de retrait prévue.", "Date manquante", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var pickupDate = !_multiplePickupDatesEnabled && _items.Count > 0
            ? _items[0].ExpectedPickupAt
            : PickupDate.SelectedDate.Value.Date;
        _items.Add(new TicketItemDraft(tariff.Name, DescriptionInput.Text.Trim(), price, pickupDate));
        if (!_multiplePickupDatesEnabled) PickupDate.IsEnabled = false;
        DescriptionInput.Clear();
        UpdateTotal();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is TicketItemDraft item) _items.Remove(item);
        if (!_multiplePickupDatesEnabled && _items.Count == 0) PickupDate.IsEnabled = true;
        UpdateTotal();
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (ClientCombo.SelectedItem is not PressingDataService.ClientRow client)
        {
            MessageBox.Show(this, "Sélectionne un client.", "Client manquant", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_items.Count == 0)
        {
            MessageBox.Show(this, "Ajoute au moins un article.", "Ticket vide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!TryReadMoney(PaidAmountInput.Text, out var paid) || paid < 0 || paid > GetTotal())
        {
            MessageBox.Show(this, "Le montant encaissé doit être compris entre 0 et le total du ticket.", "Montant incorrect", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var methodTag = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        var surchargePerItem = _expressEnabled && ExpressCheck.IsChecked == true ? _expressSurcharge : 0;
        var ticketItems = _items.Select(item => new PressingDataService.NewTicketItem(
            item.Category, item.Description, item.UnitPrice,
            new DateTimeOffset(item.ExpectedPickupAt, TimeZoneInfo.Local.GetUtcOffset(item.ExpectedPickupAt)), surchargePerItem)).ToArray();

        Request = new NewOperationRequest(client, _expressEnabled && ExpressCheck.IsChecked == true, ticketItems, paid, methodTag);
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ExpressCheck_Changed(object sender, RoutedEventArgs e) => UpdateTotal();

    private decimal GetTotal() => _items.Sum(x => x.UnitPrice) + (ExpressCheck.IsChecked == true && _items.Count > 0 ? _expressSurcharge : 0m);

    private void UpdateTotal() => TotalText.Text = $"Total : {GetTotal():N0} FCFA";

    private static bool TryReadMoney(string text, out decimal amount) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out amount)
        || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);

    private sealed record TicketItemDraft(string Category, string Description, decimal UnitPrice, DateTime ExpectedPickupAt);
}

public sealed record NewOperationRequest(
    PressingDataService.ClientRow Client,
    bool IsExpress,
    IReadOnlyList<PressingDataService.NewTicketItem> Items,
    decimal AmountPaid,
    string PaymentMethod);
