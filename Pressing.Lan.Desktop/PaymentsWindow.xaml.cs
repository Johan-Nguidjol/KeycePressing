using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre d'enregistrement et de consultation des paiements d'un ticket.

/// </summary>

public partial class PaymentsWindow:Window
{
 private readonly PressingApiClient _api;private List<DebtRecord> _debts=[];private bool _loading;
 public PaymentsWindow(PressingApiClient api){InitializeComponent();_api=api;Loaded+=async(_,_)=>await LoadClientsAsync();}
 private async Task LoadClientsAsync(){try{_loading=true;ClientInput.ItemsSource=await _api.LoadClientsAsync();if(ClientInput.Items.Count>0)ClientInput.SelectedIndex=0;else StatusText.Text="Aucun client n’est enregistré.";}catch(Exception ex){StatusText.Text=ex.Message;}finally{_loading=false;}if(ClientInput.SelectedItem is ClientRecord c)await LoadDebtsAsync(c);}
 private async void ClientInput_SelectionChanged(object sender,SelectionChangedEventArgs e){if(!_loading&&ClientInput.SelectedItem is ClientRecord c)await LoadDebtsAsync(c);}
 private async Task LoadDebtsAsync(ClientRecord client){try{_debts=await _api.LoadClientDebtsAsync(client.Id);DebtsGrid.ItemsSource=_debts;StatusText.Text=_debts.Count==0?client.FullName+" n’a aucun impayé.":_debts.Count+" commande(s) impayée(s) pour "+client.FullName+".";}catch(Exception ex){StatusText.Text=ex.Message;}}
 private async void Refresh_Click(object sender,RoutedEventArgs e){if(ClientInput.SelectedItem is ClientRecord c)await LoadDebtsAsync(c);}
 private void DebtsGrid_SelectionChanged(object sender,SelectionChangedEventArgs e){if(DebtsGrid.SelectedItem is DebtRecord d)AmountInput.Text=d.Balance.ToString("0.##",CultureInfo.InvariantCulture);}
 private async void Pay_Click(object sender,RoutedEventArgs e){if(DebtsGrid.SelectedItem is not DebtRecord d){MessageBox.Show(this,"Sélectionne une commande impayée.","Commande requise",MessageBoxButton.OK,MessageBoxImage.Information);return;}if(!decimal.TryParse(AmountInput.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var amount)&&!decimal.TryParse(AmountInput.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out amount)||amount<=0||amount>d.Balance){MessageBox.Show(this,"Le montant doit être positif et ne pas dépasser le solde.","Montant invalide",MessageBoxButton.OK,MessageBoxImage.Warning);return;}try{await _api.CollectPaymentAsync(d.TicketId,amount,(MethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()??"Cash");if(ClientInput.SelectedItem is ClientRecord c)await LoadDebtsAsync(c);StatusText.Text="Paiement enregistré.";}catch(Exception ex){MessageBox.Show(this,ex.Message,"Paiement impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}}
}
