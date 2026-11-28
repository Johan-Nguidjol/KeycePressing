using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class HistoryWindow : Window
{
    private readonly PressingDataService _data;
    private List<PressingDataService.OperationHistoryEntry> _allRecords = [];
    private List<PressingDataService.OperationHistoryEntry> _visibleRecords = [];

    public HistoryWindow(PressingDataService data)
    {
        InitializeComponent();
        _data = data;
        Loaded += async (_, _) => await LoadHistoryAsync();
    }

    private async Task LoadHistoryAsync()
    {
        StatusText.Text = "Chargement de l’historique…";
        try
        {
            _allRecords = await _data.LoadOperationHistoryAsync();
            ApplyFilters();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Le chargement a échoué.";
            MessageBox.Show(this, ex.Message, "Historique indisponible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Filter_Click(object sender, RoutedEventArgs e) => ApplyFilters();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadHistoryAsync();

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        OperationFilter.SelectedIndex = 0;
        FromDate.SelectedDate = null;
        ToDate.SelectedDate = null;
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        var query = SearchInput.Text.Trim();
        var operation = (OperationFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? string.Empty;
        var from = FromDate.SelectedDate?.Date;
        var through = ToDate.SelectedDate?.Date.AddDays(1);

        _visibleRecords = _allRecords.Where(row =>
                (string.IsNullOrEmpty(operation) || row.OperationCode == operation)
                && (from is null || row.OccurredAt.ToLocalTime().Date >= from.Value)
                && (through is null || row.OccurredAt.ToLocalTime() < through.Value)
                && (query.Length == 0
                    || row.Client.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || row.TicketNumber.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || row.Details.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
        HistoryGrid.ItemsSource = _visibleRecords;
        StatusText.Text = $"{_visibleRecords.Count:N0} opération(s) affichée(s) sur {_allRecords.Count:N0}.";
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_visibleRecords.Count == 0)
        {
            MessageBox.Show(this, "Aucune opération à exporter avec les filtres actuels.", "Export CSV", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Exporter l’historique des opérations",
            Filter = "Fichier CSV (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = $"Historique-pressing-{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var csv = new StringBuilder();
            csv.AppendLine("Date et heure;Client;Opération;Détails;Montant FCFA;Ticket");
            foreach (var row in _visibleRecords)
            {
                csv.AppendLine(string.Join(';', new[]
                {
                    Csv(row.DisplayDate), Csv(row.Client), Csv(row.Operation), Csv(row.Details),
                    Csv(row.Amount?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty), Csv(row.TicketNumber)
                }));
            }
            await File.WriteAllTextAsync(dialog.FileName, csv.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            MessageBox.Show(this, $"L’export contient {_visibleRecords.Count:N0} opération(s).", "Export terminé", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Export impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
