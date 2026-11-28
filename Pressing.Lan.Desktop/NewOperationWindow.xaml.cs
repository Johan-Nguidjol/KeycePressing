using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

public partial class NewOperationWindow : Window
{
    private readonly decimal _expressSurcharge;
    private readonly bool _multiplePickupDates;
    private readonly ObservableCollection<NewOperationItem> _items = [];
    private string? _selectedPhotoPath;
    private string? _selectedPhotoHash;
    public NewOperationRequest? Request { get; private set; }

    public NewOperationWindow(IReadOnlyList<ClientRecord> clients, IReadOnlyList<TariffRecord> tariffs,
        PressingSettingsRecord settings, ClientRecord? selectedClient)
    {
        InitializeComponent();
        MaxHeight=SystemParameters.WorkArea.Height;Height=Math.Min(760,MaxHeight-12);Width=Math.Min(1020,SystemParameters.WorkArea.Width-12);
        PaidAmountInput.TextChanged += PaidAmountInput_TextChanged;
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
        UpdateTotal();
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
            PhotoNameText.Text = System.IO.Path.GetFileName(dialog.FileName) + " · photo liée à cet article";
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
        var treatments=GetSelectedTreatments();
        if(treatments.Count==0){MessageBox.Show(this,"Sélectionne au moins une opération à effectuer sur l’article.","Opération manquante",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
        var pickup = PickupDate.SelectedDate.Value.Date;
        if (!_multiplePickupDates && _items.Count > 0) pickup = _items[0].ExpectedPickupAt.Date;
        var description=DescriptionInput.Text.Trim();
        var photoName=_selectedPhotoPath is null?"—":System.IO.Path.GetFileName(_selectedPhotoPath);
        var duplicateIndex=_items.ToList().FindIndex(x=>string.Equals(x.Category,tariff.Name,StringComparison.OrdinalIgnoreCase)&&string.Equals(x.Description,description,StringComparison.OrdinalIgnoreCase)&&x.UnitPrice==price&&x.ExpectedPickupAt.Date==pickup&&string.Equals(x.PhotoHash,_selectedPhotoHash,StringComparison.OrdinalIgnoreCase)&&x.Treatments.SequenceEqual(treatments,StringComparer.OrdinalIgnoreCase));
        if(duplicateIndex>=0)_items[duplicateIndex]=_items[duplicateIndex] with{Quantity=_items[duplicateIndex].Quantity+quantity};
        else
        {
            if(_items.Count>=30){MessageBox.Show(this,"Un ticket peut contenir au maximum 30 lignes d’articles différents.","Limite du ticket",MessageBoxButton.OK,MessageBoxImage.Information);return;}
            _items.Add(new NewOperationItem(tariff.Name, description, quantity, price, pickup, _selectedPhotoHash, photoName,treatments));
        }
        QuantityInput.Text = "1";
        _selectedPhotoPath = null;
        _selectedPhotoHash = null;
        PhotoNameText.Text = "Aucune photo associée";
        WashCheck.IsChecked=RinseCheck.IsChecked=SpinCheck.IsChecked=DryCheck.IsChecked=IronCheck.IsChecked=true;StainCheck.IsChecked=DryCleanCheck.IsChecked=FoldCheck.IsChecked=StarchCheck.IsChecked=false;
        DescriptionInput.Clear();
        UpdateTotal();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is NewOperationItem item) _items.Remove(item);
        UpdateTotal();
    }

    private void ExpressCheck_Changed(object sender, RoutedEventArgs e) => UpdateTotal();
    private decimal Total => _items.Sum(x => x.LineTotal) + (_items.Count > 0 && ExpressCheck.IsChecked == true ? _expressSurcharge : 0m);
    private void UpdateTotal()
    {
        TotalText.Text = "Total : " + Total.ToString("N0") + " FCFA";
        PieceCountText.Text = _items.Sum(x => x.Quantity).ToString("N0") + (_items.Sum(x => x.Quantity) == 1 ? " article" : " articles");
        var paid=TryReadMoney(PaidAmountInput.Text,out var value)?value:0m;
        RemainingText.Text="Reste : "+Math.Max(0,Total-paid).ToString("N0")+" FCFA";
    }
    private void PaidAmountInput_TextChanged(object sender, TextChangedEventArgs e) => UpdateTotal();

    private void Create_Click(object sender, RoutedEventArgs e)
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
        if (!TryReadMoney(PaidAmountInput.Text, out var paid) || paid < 0 || paid > Total)
        {
            MessageBox.Show(this, "L’acompte doit être compris entre zéro et le total du ticket.", "Montant incorrect", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var method = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        var items = _items.Select(x => new CreateTicketItemRequest(x.Category,x.Description,x.Quantity,x.UnitPrice,x.ExpectedPickupAt.Date,x.PhotoHash,x.Treatments)).ToArray();
        Request = new NewOperationRequest(client, ExpressCheck.IsChecked == true, _expressSurcharge, items, paid, method, NotesInput.Text.Trim());
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private List<string> GetSelectedTreatments(){var selected=new List<string>();if(WashCheck.IsChecked==true)selected.Add("Lavage");if(RinseCheck.IsChecked==true)selected.Add("Rinçage");if(SpinCheck.IsChecked==true)selected.Add("Essorage");if(DryCheck.IsChecked==true)selected.Add("Séchage");if(IronCheck.IsChecked==true)selected.Add("Repassage");if(StainCheck.IsChecked==true)selected.Add("Détachage");if(DryCleanCheck.IsChecked==true)selected.Add("Nettoyage à sec");if(FoldCheck.IsChecked==true)selected.Add("Pliage");if(StarchCheck.IsChecked==true)selected.Add("Amidonnage");return selected;}
    private static bool TryReadMoney(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) ||
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
}

public sealed record NewOperationItem(string Category, string Description, int Quantity, decimal UnitPrice,
    DateTime ExpectedPickupAt, string? PhotoHash, string PhotoName,IReadOnlyList<string> Treatments)
{
    public decimal LineTotal=>Quantity*UnitPrice;
    public string TreatmentsLabel=>string.Join(", ",Treatments);
}
public sealed record NewOperationRequest(ClientRecord Client, bool IsExpress, decimal ExpressSurcharge,
    IReadOnlyList<CreateTicketItemRequest> Items, decimal AmountPaid, string PaymentMethod,string Notes);
