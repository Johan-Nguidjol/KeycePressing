using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de statistiques et graphiques d'activité du pressing.

/// </summary>

public partial class StatisticsWindow : Window
{
    private readonly PressingApiClient _api;
    private bool _loaded;

    public StatisticsWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) =>
        {
            _loaded = true;
            await LoadAsync();
        };
    }

    private int SelectedDays => int.TryParse((PeriodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var d) ? d : 7;

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void Period_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded) await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var days = SelectedDays;
            var stats = await _api.LoadStatsAsync(days);
            CollectedLabel.Text = $"Encaissements · {days} jours";
            ExpensesLabel.Text = $"Dépenses · {days} jours";
            CollectedText.Text = stats.TotalCollected.ToString("N0") + " FCFA";
            ExpensesText.Text = stats.TotalExpenses.ToString("N0") + " FCFA";
            OutstandingText.Text = stats.OutstandingTotal.ToString("N0") + " FCFA";

            var visibleSeries = days <= 14 ? stats.DailySeries : stats.DailySeries.TakeLast(14).ToList();
            var max = visibleSeries.Select(x => x.Collected).DefaultIfEmpty().Max();
            var culture = CultureInfo.GetCultureInfo("fr-FR");
            RevenueItems.ItemsSource = visibleSeries.Select(x => new RevenueBar(
                days <= 7 ? x.Date.ToString("ddd dd", culture) : x.Date.ToString("dd/MM", culture),
                x.Collected,
                max <= 0 ? 0 : (double)(x.Collected / max * 100),
                x.Collected.ToString("N0") + " FCFA")).ToList();

            MethodsGrid.ItemsSource = stats.PaymentMethods;
            TopClientsGrid.ItemsSource = stats.TopClients;

            var items = await _api.LoadItemsAsync();
            var cats = items.GroupBy(x => x.Category).Select(g => new { g.Key, Count = g.Sum(x => x.Quantity) }).OrderByDescending(x => x.Count).Take(8).ToList();
            var total = cats.Sum(x => x.Count);
            ServicesItems.ItemsSource = cats.Select(x => new CategoryBar(x.Key, total == 0 ? 0 : (double)x.Count / total * 100, x.Count.ToString("N0"))).ToList();
            StatusText.Text = "Statistiques agrégées actualisées depuis MariaDB.";
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private sealed record RevenueBar(string DayLabel, decimal Amount, double Percent, string AmountLabel);
    private sealed record CategoryBar(string Name, double Percent, string CountLabel);
}
