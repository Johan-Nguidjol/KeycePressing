using System.Globalization;
using System.Windows;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

public partial class StatisticsWindow:Window
{
 private readonly PressingApiClient _api;public StatisticsWindow(PressingApiClient api){InitializeComponent();_api=api;Loaded+=async(_,_)=>await LoadAsync();}
 private async void Refresh_Click(object sender,RoutedEventArgs e)=>await LoadAsync();
 private async Task LoadAsync(){try{var dates=Enumerable.Range(0,7).Select(i=>DateTime.Today.AddDays(-6+i)).ToArray();var finance=await Task.WhenAll(dates.Select(d=>_api.LoadFinanceAsync(d)));var max=finance.Select(x=>x.CollectedToday).DefaultIfEmpty().Max();RevenueItems.ItemsSource=finance.Select(x=>new RevenueBar(x.Date.ToString("ddd",CultureInfo.GetCultureInfo("fr-FR")),x.CollectedToday,max<=0?0:(double)(x.CollectedToday/max*100),x.CollectedToday.ToString("N0")+" FCFA")).ToList();CollectedText.Text=finance.Sum(x=>x.CollectedToday).ToString("N0")+" FCFA";ExpensesText.Text=finance.Sum(x=>x.ExpensesToday).ToString("N0")+" FCFA";var summary=await _api.LoadDashboardAsync();OutstandingText.Text=(summary.OutstandingTotal??0).ToString("N0")+" FCFA";var items=await _api.LoadItemsAsync();var cats=items.GroupBy(x=>x.Category).Select(g=>new{g.Key,Count=g.Sum(x=>x.Quantity)}).OrderByDescending(x=>x.Count).Take(8).ToList();var total=cats.Sum(x=>x.Count);ServicesItems.ItemsSource=cats.Select(x=>new CategoryBar(x.Key,total==0?0:(double)x.Count/total*100,x.Count.ToString("N0"))).ToList();StatusText.Text="Données actualisées depuis MariaDB.";}catch(Exception ex){StatusText.Text=ex.Message;}}
 private sealed record RevenueBar(string DayLabel,decimal Amount,double Percent,string AmountLabel);
 private sealed record CategoryBar(string Name,double Percent,string CountLabel);
}
