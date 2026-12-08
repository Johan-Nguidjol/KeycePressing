using System.Windows;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre d'historique des opérations et tickets archivés.

/// </summary>

public partial class HistoryWindow : Window
{
    private readonly PressingApiClient _api;
    public HistoryWindow(PressingApiClient api) { InitializeComponent(); _api=api; Loaded+=async(_,_)=>await LoadAsync(); }
    private async Task LoadAsync()
    {
        try { HistoryGrid.ItemsSource=await _api.LoadHistoryAsync(FromDate.SelectedDate,ToDate.SelectedDate); }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"Historique indisponible",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }
    private async void Filter_Click(object sender,RoutedEventArgs e)=>await LoadAsync();
    private async void Refresh_Click(object sender,RoutedEventArgs e)=>await LoadAsync();
}
