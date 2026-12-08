using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de gestion de la grille tarifaire des articles et services.

/// </summary>

public partial class TariffWindow : Window
{
    private readonly PressingApiClient _api;
    public TariffWindow(PressingApiClient api){InitializeComponent();_api=api;Loaded+=async(_,_)=>await LoadAsync();}
    private async Task LoadAsync(){try{TariffsGrid.ItemsSource=await _api.LoadTariffsAsync();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Tarifs indisponibles",MessageBoxButton.OK,MessageBoxImage.Warning);}}
    private void TariffsGrid_SelectionChanged(object sender,SelectionChangedEventArgs e){if(TariffsGrid.SelectedItem is not TariffRecord t)return;NameInput.Text=t.Name;PriceInput.Text=t.Price.ToString("0.##",CultureInfo.InvariantCulture);OrderInput.Text=t.DisplayOrder.ToString();ActiveInput.IsChecked=t.IsActive;}
    private async void Add_Click(object sender,RoutedEventArgs e)=>await SaveAsync(null);
    private async void Save_Click(object sender,RoutedEventArgs e)=>await SaveAsync(TariffsGrid.SelectedItem as TariffRecord);
    private async Task SaveAsync(TariffRecord? selected)
    {
        if(string.IsNullOrWhiteSpace(NameInput.Text)||!decimal.TryParse(PriceInput.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var price)&&!decimal.TryParse(PriceInput.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out price)||price<0||!int.TryParse(OrderInput.Text,out var order)){MessageBox.Show(this,"Saisis un nom, un prix et un ordre valides.","Tarif invalide",MessageBoxButton.OK,MessageBoxImage.Information);return;}
        try{await _api.SaveTariffAsync(selected,new TariffInputRecord(NameInput.Text.Trim(),price,order,ActiveInput.IsChecked==true));await LoadAsync();TariffsGrid.SelectedItem=null;}catch(Exception ex){MessageBox.Show(this,ex.Message,"Enregistrement impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private void Clear_Click(object sender,RoutedEventArgs e){TariffsGrid.SelectedItem=null;NameInput.Clear();PriceInput.Clear();OrderInput.Text="1";ActiveInput.IsChecked=true;}
}
