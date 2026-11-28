using System.Windows;
using System.Windows.Controls;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

public partial class TicketOrdersWindow : Window
{
 private readonly PressingApiClient _api;private List<ItemStatusRecord> _allItems=[];
 public TicketOrdersWindow(PressingApiClient api){InitializeComponent();_api=api;Loaded+=async(_,_)=>{try{_allItems=await _api.LoadItemsAsync();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Articles indisponibles",MessageBoxButton.OK,MessageBoxImage.Warning);}await LoadAsync();};}
 private string? SelectedStatus=>(StatusFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString();
 private async Task LoadAsync()
 {
  try{TicketsGrid.ItemsSource=await _api.LoadTicketsAsync(QueryInput.Text,SelectedStatus,FromDate.SelectedDate,ToDate.SelectedDate);}
  catch(Exception ex){MessageBox.Show(this,ex.Message,"Commandes indisponibles",MessageBoxButton.OK,MessageBoxImage.Warning);}
 }
 private async void Search_Click(object sender,RoutedEventArgs e)=>await LoadAsync();
 private async void Refresh_Click(object sender,RoutedEventArgs e){_allItems=await _api.LoadItemsAsync();await LoadAsync();}
 private void TicketsGrid_SelectionChanged(object sender,SelectionChangedEventArgs e)
 {
  if(TicketsGrid.SelectedItem is not TicketSummary ticket){ItemsGrid.ItemsSource=null;SelectedTicketText.Text="Sélectionne un ticket pour afficher ses articles.";TicketNotesText.Text="";return;}
  var items=_allItems.Where(x=>x.TicketId==ticket.Id).ToList();ItemsGrid.ItemsSource=items;SelectedTicketText.Text=ticket.TicketNumber+" · "+ticket.ClientName+" · "+ticket.ItemCount+" article(s) · reste dû "+ticket.BalanceText;TicketNotesText.Text=string.IsNullOrWhiteSpace(ticket.Notes)?"Aucune observation.":"Observations : "+ticket.Notes;
 }
 private void ManageStatus_Click(object sender,RoutedEventArgs e){new ItemStatusWindow(_api){Owner=this}.ShowDialog();_ = RefreshAfterStatusAsync();}
 private async void ExportPdf_Click(object sender,RoutedEventArgs e)
 {
  if(TicketsGrid.SelectedItem is not TicketSummary ticket){MessageBox.Show(this,"Sélectionne un ticket à exporter.","Ticket requis",MessageBoxButton.OK,MessageBoxImage.Information);return;}
  try{var path=await TicketDocumentService.SavePdfAsync(_api,ticket.Id);MessageBox.Show(this,"PDF enregistré :\n"+path,"Export PDF",MessageBoxButton.OK,MessageBoxImage.Information);}
  catch(Exception ex){MessageBox.Show(this,ex.Message,"Export PDF impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}
 }
 private async void ExportWord_Click(object sender,RoutedEventArgs e)
 {
  if(TicketsGrid.SelectedItem is not TicketSummary ticket){MessageBox.Show(this,"Sélectionne un ticket à exporter.","Ticket requis",MessageBoxButton.OK,MessageBoxImage.Information);return;}
  try{var path=await TicketDocumentService.SaveWordAsync(_api,ticket.Id);MessageBox.Show(this,"Document Word enregistré :\n"+path,"Export Word",MessageBoxButton.OK,MessageBoxImage.Information);}
  catch(Exception ex){MessageBox.Show(this,ex.Message,"Export Word impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}
 }
 private async Task RefreshAfterStatusAsync(){_allItems=await _api.LoadItemsAsync();if(TicketsGrid.SelectedItem is TicketSummary t)ItemsGrid.ItemsSource=_allItems.Where(x=>x.TicketId==t.Id).ToList();}
}
