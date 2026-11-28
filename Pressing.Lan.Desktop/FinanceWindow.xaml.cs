using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

public partial class FinanceWindow : Window
{
 private readonly PressingApiClient _api;
 public FinanceWindow(PressingApiClient api){InitializeComponent();_api=api;DateInput.SelectedDate=DateTime.Today;Loaded+=async(_,_)=>await LoadAsync();}
 private async Task LoadAsync(){try{var f=await _api.LoadFinanceAsync(DateInput.SelectedDate??DateTime.Today);CollectedText.Text=f.CollectedToday.ToString("N0")+" FCFA";ExpensesText.Text=f.ExpensesToday.ToString("N0")+" FCFA";TheoreticalText.Text=f.TheoreticalCash.ToString("N0")+" FCFA";OutstandingText.Text="Impayés clients : "+f.OutstandingTotal.ToString("N0")+" FCFA";DebtsGrid.ItemsSource=f.Debts;ExpensesGrid.ItemsSource=f.Expenses;}catch(Exception ex){MessageBox.Show(this,ex.Message,"Données de caisse indisponibles",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 private void DebtsGrid_SelectionChanged(object sender,SelectionChangedEventArgs e){if(DebtsGrid.SelectedItem is DebtRecord d){SelectedText.Text=d.TicketNumber+" · "+d.ClientName+" · reste "+d.BalanceText;AmountInput.Text=d.Balance.ToString("0.##",CultureInfo.InvariantCulture);}}
 private async void Refresh_Click(object sender,RoutedEventArgs e)=>await LoadAsync();
 private async void Pay_Click(object sender,RoutedEventArgs e)
 {
  if(DebtsGrid.SelectedItem is not DebtRecord d){MessageBox.Show(this,"Sélectionne un ticket impayé.","Sélection requise",MessageBoxButton.OK,MessageBoxImage.Information);return;}
  if(!decimal.TryParse(AmountInput.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var amount)&&!decimal.TryParse(AmountInput.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out amount)||amount<=0){MessageBox.Show(this,"Saisis un montant valide.","Montant invalide",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
  var method=(MethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()??"Cash";
  try{await _api.CollectPaymentAsync(d.TicketId,amount,method);await LoadAsync();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Paiement refusé",MessageBoxButton.OK,MessageBoxImage.Warning);}
 }
 private async void Expense_Click(object sender,RoutedEventArgs e)
 {
  var category=ExpenseCategory.Text.Trim();if(string.IsNullOrWhiteSpace(category)||!decimal.TryParse(ExpenseAmount.Text,NumberStyles.Number,CultureInfo.CurrentCulture,out var amount)&&!decimal.TryParse(ExpenseAmount.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out amount)||amount<=0){MessageBox.Show(this,"Saisis une catégorie et un montant de dépense valides.","Dépense invalide",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
  try{await _api.AddExpenseAsync(category,ExpenseDescription.Text,amount);ExpenseDescription.Clear();ExpenseAmount.Clear();await LoadAsync();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Enregistrement impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}
 }
}
