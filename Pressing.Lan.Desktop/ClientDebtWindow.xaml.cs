using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de suivi et de règlement des dettes clients.

/// </summary>

public partial class ClientDebtWindow : Window
{
 private readonly PressingApiClient _api;private readonly ClientRecord _client;
 public decimal RemainingBalance{get;private set;}
 public ClientDebtWindow(PressingApiClient api,ClientRecord client){InitializeComponent();_api=api;_client=client;ClientText.Text=client.FullName+" · "+client.PhoneNumber;Loaded+=async(_,_)=>await LoadAsync();}
 private async Task LoadAsync(){try{var debts=await _api.LoadClientDebtsAsync(_client.Id);DebtsGrid.ItemsSource=debts;RemainingBalance=debts.Sum(x=>x.Balance);BalanceText.Text="Solde restant : "+RemainingBalance.ToString("N0")+" FCFA";if(debts.Count==0)SelectedText.Text="Toutes les anciennes commandes sont réglées.";}catch(Exception ex){MessageBox.Show(this,ex.Message,"Dettes indisponibles",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 private void DebtsGrid_SelectionChanged(object sender,SelectionChangedEventArgs e){if(DebtsGrid.SelectedItem is DebtRecord d){SelectedText.Text=d.TicketNumber+" · reste dû "+d.BalanceText;AmountInput.Text=d.Balance.ToString("0.##",CultureInfo.InvariantCulture);}}
 private async void Refresh_Click(object sender,RoutedEventArgs e)=>await LoadAsync();
 private async void Pay_Click(object sender,RoutedEventArgs e)
 {
  if(DebtsGrid.SelectedItem is not DebtRecord debt){MessageBox.Show(this,"Sélectionne une commande impayée.","Commande requise",MessageBoxButton.OK,MessageBoxImage.Information);return;}
  if(!decimal.TryParse(AmountInput.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var amount)&&!decimal.TryParse(AmountInput.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out amount)||amount<=0||amount>debt.Balance){MessageBox.Show(this,"Saisis un montant positif qui ne dépasse pas le reste dû.","Montant invalide",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
  var method=(MethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()??"Cash";
  try{await _api.CollectPaymentAsync(debt.TicketId,amount,method);await LoadAsync();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Paiement impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}
 }
}
