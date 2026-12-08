using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de création d'un nouveau ticket de dépôt (client, articles, traitements, paiement).

/// </summary>

public partial class NewOperationWindow : Window
{
    private readonly PressingApiClient? _api;
    private readonly decimal _expressSurcharge;
    private readonly bool _multiplePickupDates;
    private readonly ObservableCollection<NewOperationItem> _items = [];
    private readonly Func<NewOperationRequest, Task<bool>>? _onSubmitAsync;
    private decimal _availableCredit;
    private string? _selectedPhotoPath;
    private string? _selectedPhotoHash;
    public NewOperationRequest? Request { get; private set; }

    public NewOperationWindow(IReadOnlyList<ClientRecord> clients, IReadOnlyList<TariffRecord> tariffs,
        PressingSettingsRecord settings, ClientRecord? selectedClient, PressingApiClient? api = null,
        Func<NewOperationRequest, Task<bool>>? onSubmitAsync = null)
    {
        InitializeComponent();
        _api = api;
        _onSubmitAsync = onSubmitAsync;
        MaxHeight = SystemParameters.WorkArea.Height;
        Height = Math.Min(800, MaxHeight - 12);
        Width = Math.Min(1080, SystemParameters.WorkArea.Width - 12);

        PaidAmountInput.TextChanged += MoneyInputs_TextChanged;
        DiscountAmountInput.TextChanged += MoneyInputs_TextChanged;
        CreditUsedInput.TextChanged += MoneyInputs_TextChanged;

        _expressSurcharge = settings.ExpressSurcharge;
        _multiplePickupDates = settings.MultiplePickupDatesEnabled;
        ClientCombo.ItemsSource = clients;
        if (selectedClient is not null) ClientCombo.SelectedItem = clients.FirstOrDefault(x => x.Id == selectedClient.Id);
        if (ClientCombo.SelectedItem is null && clients.Count > 0) ClientCombo.SelectedIndex = 0;

        var activeTariffs = tariffs.Where(x => x.IsActive).ToList();
        CategoryCombo.ItemsSource = activeTariffs;
        if (activeTariffs.Count > 0) CategoryCombo.SelectedIndex = 0;
        ItemsGrid.ItemsSource = _items;
        PickupDate.SelectedDate = DateTime.Today.AddDays(2);
        ExpressCheck.IsEnabled = settings.ExpressEnabled;
        SurchargeText.Text = "Supplément express : " + _expressSurcharge.ToString("N0") + " FCFA";
        Loaded += async (_, _) => await RefreshSelectedClientCreditAsync();
        UpdateTotal();
    }

    private async void ClientCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) await RefreshSelectedClientCreditAsync();
    }

    private async Task RefreshSelectedClientCreditAsync()
    {
        if (_api is null || ClientCombo.SelectedItem is not ClientRecord client)
        {
            _availableCredit = 0m;
            ClientLoyaltyInfoText.Text = "Fidélité : — pts · Avoir disponible : 0 FCFA";
            UseMaxCreditButton.IsEnabled = false;
            return;
        }
        try
        {
            var summary = await _api.LoadClientSummaryAsync(client.Id);
            _availableCredit = summary.CreditBalance;
            ClientLoyaltyInfoText.Text = $"Fidélité : {summary.LoyaltyPoints:N0} pts · Avoir disponible : {_availableCredit:N0} FCFA";
            UseMaxCreditButton.IsEnabled = _availableCredit > 0m;
        }
        catch
        {
            _availableCredit = 0m;
            UseMaxCreditButton.IsEnabled = false;
        }
    }

    private void CategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoryCombo.SelectedItem is TariffRecord tariff)
            PriceInput.Text = tariff.Price.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void ChoosePhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choisir la photo de l’article", Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _selectedPhotoPath = dialog.FileName;
            _selectedPhotoHash = PhotoHash.Compute(dialog.FileName);
            PhotoNameText.Text = System.IO.Path.GetFileName(dialog.FileName) + " · photo prête à être archivée sur le serveur";
        }
        catch (Exception ex)
        {
            _selectedPhotoPath = null;
            _selectedPhotoHash = null;
            MessageBox.Show(this, ex.Message, "Photo illisible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryCombo.SelectedItem is not TariffRecord tariff)
        {
            MessageBox.Show(this, "Aucune catégorie tarifaire. Vérifie la grille tarifaire.", "Catégorie manquante", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        if (!int.TryParse(QuantityInput.Text, out var quantity) || quantity < 1 || quantity > 200 || _items.Sum(x => x.Quantity) + quantity > 200)
        {
            MessageBox.Show(this, "La quantité doit être positive et le ticket peut contenir au maximum 200 pièces.", "Quantité incorrecte", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var treatments = GetSelectedTreatments();
        if (treatments.Count == 0)
        {
            MessageBox.Show(this, "Sélectionne au moins une opération à effectuer sur l’article.", "Opération manquante", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var pickup = PickupDate.SelectedDate.Value.Date;
        if (!_multiplePickupDates && _items.Count > 0) pickup = _items[0].ExpectedPickupAt.Date;
        var description = DescriptionInput.Text.Trim();
        var photoName = _selectedPhotoPath is null ? "—" : System.IO.Path.GetFileName(_selectedPhotoPath);
        var duplicateIndex = _items.ToList().FindIndex(x =>
            string.Equals(x.Category, tariff.Name, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Description, description, StringComparison.OrdinalIgnoreCase) &&
            x.UnitPrice == price &&
            x.ExpectedPickupAt.Date == pickup &&
            string.Equals(x.PhotoHash, _selectedPhotoHash, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.LocalPhotoPath, _selectedPhotoPath, StringComparison.OrdinalIgnoreCase) &&
            x.Treatments.SequenceEqual(treatments, StringComparer.OrdinalIgnoreCase));

        if (duplicateIndex >= 0)
            _items[duplicateIndex] = _items[duplicateIndex] with { Quantity = _items[duplicateIndex].Quantity + quantity };
        else
        {
            if (_items.Count >= 30)
            {
                MessageBox.Show(this, "Un ticket peut contenir au maximum 30 lignes d’articles différents.", "Limite du ticket", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _items.Add(new NewOperationItem(tariff.Name, description, quantity, price, pickup, _selectedPhotoHash, photoName, treatments, _selectedPhotoPath));
        }
        QuantityInput.Text = "1";
        _selectedPhotoPath = null;
        _selectedPhotoHash = null;
        PhotoNameText.Text = "Aucune photo associée";
        WashCheck.IsChecked = RinseCheck.IsChecked = SpinCheck.IsChecked = DryCheck.IsChecked = IronCheck.IsChecked = true;
        StainCheck.IsChecked = DryCleanCheck.IsChecked = FoldCheck.IsChecked = StarchCheck.IsChecked = false;
        DescriptionInput.Clear();
        UpdateTotal();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is NewOperationItem item) _items.Remove(item);
        UpdateTotal();
    }

    private void UseMaxCredit_Click(object sender, RoutedEventArgs e)
    {
        var discount = TryReadMoney(DiscountAmountInput.Text, out var d) && d > 0 ? d : 0m;
        var net = Math.Max(0m, GrossTotal - discount);
        var maxUsable = Math.Min(_availableCredit, net);
        CreditUsedInput.Text = maxUsable.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void ExpressCheck_Changed(object sender, RoutedEventArgs e) => UpdateTotal();
    private decimal GrossTotal => _items.Sum(x => x.LineTotal) + (_items.Count > 0 && ExpressCheck.IsChecked == true ? _expressSurcharge : 0m);

    private void UpdateTotal()
    {
        var discount = TryReadMoney(DiscountAmountInput.Text, out var d) && d > 0 ? d : 0m;
        var netTotal = Math.Max(0m, GrossTotal - discount);
        var creditUsed = TryReadMoney(CreditUsedInput.Text, out var c) && c > 0 ? c : 0m;
        var paid = TryReadMoney(PaidAmountInput.Text, out var p) && p > 0 ? p : 0m;

        TotalText.Text = "Total net : " + netTotal.ToString("N0") + " FCFA";
        PieceCountText.Text = _items.Sum(x => x.Quantity).ToString("N0") + (_items.Sum(x => x.Quantity) == 1 ? " article" : " articles");
        RemainingText.Text = "Reste : " + Math.Max(0m, netTotal - creditUsed - paid).ToString("N0") + " FCFA";
    }

    private void MoneyInputs_TextChanged(object sender, TextChangedEventArgs e) => UpdateTotal();

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (ClientCombo.SelectedItem is not ClientRecord client)
        {
            MessageBox.Show(this, "Sélectionne un client.", "Client manquant", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_items.Count == 0)
        {
            MessageBox.Show(this, "Ajoute au moins un article.", "Ticket vide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!TryReadMoney(DiscountAmountInput.Text, out var discount) || discount < 0 || discount > GrossTotal)
        {
            MessageBox.Show(this, "La remise doit être comprise entre 0 et le total brut.", "Remise invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var netTotal = Math.Max(0m, GrossTotal - discount);
        if (!TryReadMoney(CreditUsedInput.Text, out var creditUsed) || creditUsed < 0 || creditUsed > _availableCredit || creditUsed > netTotal)
        {
            MessageBox.Show(this, $"L'avoir utilisé ne peut pas dépasser l'avoir disponible ({_availableCredit:N0} FCFA) ni le total net.", "Avoir invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!TryReadMoney(PaidAmountInput.Text, out var paid) || paid < 0 || paid > Math.Max(0m, netTotal - creditUsed))
        {
            MessageBox.Show(this, "L’acompte doit être compris entre zéro et le reste à payer.", "Montant incorrect", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var method = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        Request = new NewOperationRequest(
            client,
            ExpressCheck.IsChecked == true,
            _expressSurcharge,
            _items.ToArray(),
            paid,
            method,
            NotesInput.Text.Trim(),
            discount,
            DiscountReasonInput.Text.Trim(),
            creditUsed);

        if (_onSubmitAsync is not null)
        {
            CreateButton.IsEnabled = false;
            CreateButton.Content = "Enregistrement…";
            try
            {
                if (await _onSubmitAsync(Request))
                    Close();
            }
            finally
            {
                CreateButton.IsEnabled = true;
                CreateButton.Content = "Enregistrer le dépôt";
            }
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_onSubmitAsync is not null)
            Close();
        else
            DialogResult = false;
    }

    private List<string> GetSelectedTreatments()
    {
        var selected = new List<string>();
        if (WashCheck.IsChecked == true) selected.Add("Lavage");
        if (RinseCheck.IsChecked == true) selected.Add("Rinçage");
        if (SpinCheck.IsChecked == true) selected.Add("Essorage");
        if (DryCheck.IsChecked == true) selected.Add("Séchage");
        if (IronCheck.IsChecked == true) selected.Add("Repassage");
        if (StainCheck.IsChecked == true) selected.Add("Détachage");
        if (DryCleanCheck.IsChecked == true) selected.Add("Nettoyage à sec");
        if (FoldCheck.IsChecked == true) selected.Add("Pliage");
        if (StarchCheck.IsChecked == true) selected.Add("Amidonnage");
        return selected;
    }

    private static bool TryReadMoney(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) ||
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
}

public sealed record NewOperationItem(
    string Category,
    string Description,
    int Quantity,
    decimal UnitPrice,
    DateTime ExpectedPickupAt,
    string? PhotoHash,
    string PhotoName,
    IReadOnlyList<string> Treatments,
    string? LocalPhotoPath = null)
{
    public decimal LineTotal => Quantity * UnitPrice;
    public string TreatmentsLabel => string.Join(", ", Treatments);
}

public sealed record NewOperationRequest(
    ClientRecord Client,
    bool IsExpress,
    decimal ExpressSurcharge,
    IReadOnlyList<NewOperationItem> Items,
    decimal AmountPaid,
    string PaymentMethod,
    string Notes,
    decimal DiscountAmount = 0m,
    string? DiscountReason = null,
    decimal CreditUsed = 0m);
