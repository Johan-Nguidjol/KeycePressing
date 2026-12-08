using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de suivi financier : recettes, dépenses de caisse et solde.

/// </summary>

public partial class FinanceWindow : Window
{
    private readonly PressingApiClient _api;
    private FinanceRecord? _current;

    public FinanceWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        DateInput.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var f = await _api.LoadFinanceAsync(DateInput.SelectedDate ?? DateTime.Today);
            _current = f;
            CollectedText.Text = f.CollectedToday.ToString("N0") + " FCFA";
            ExpensesText.Text = f.ExpensesToday.ToString("N0") + " FCFA";
            TheoreticalText.Text = f.TheoreticalCash.ToString("N0") + " FCFA";
            OutstandingText.Text = "Impayés clients : " + f.OutstandingTotal.ToString("N0") + " FCFA";
            DebtsGrid.ItemsSource = f.Debts;
            ExpensesGrid.ItemsSource = f.Expenses;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Données de caisse indisponibles", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void DebtsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DebtsGrid.SelectedItem is DebtRecord d)
        {
            SelectedText.Text = $"{d.TicketNumber} · {d.ClientName} · reste {d.BalanceText}";
            AmountInput.Text = d.Balance.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void Pay_Click(object sender, RoutedEventArgs e)
    {
        if (DebtsGrid.SelectedItem is not DebtRecord d)
        {
            MessageBox.Show(this, "Sélectionne un ticket impayé.", "Sélection requise", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!decimal.TryParse(AmountInput.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) &&
            !decimal.TryParse(AmountInput.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount) || amount <= 0)
        {
            MessageBox.Show(this, "Saisis un montant valide.", "Montant invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var method = (MethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        try { await _api.CollectPaymentAsync(d.TicketId, amount, method); await LoadAsync(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Paiement refusé", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void Expense_Click(object sender, RoutedEventArgs e)
    {
        var category = ExpenseCategory.Text.Trim();
        if (string.IsNullOrWhiteSpace(category) ||
            !decimal.TryParse(ExpenseAmount.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) &&
            !decimal.TryParse(ExpenseAmount.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount) || amount <= 0)
        {
            MessageBox.Show(this, "Saisis une catégorie et un montant de dépense valides.", "Dépense invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try { await _api.AddExpenseAsync(category, ExpenseDescription.Text, amount); ExpenseDescription.Clear(); ExpenseAmount.Clear(); await LoadAsync(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Enregistrement impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void DeleteExpense_Click(object sender, RoutedEventArgs e)
    {
        if (ExpensesGrid.SelectedItem is not ExpenseRecord exp)
        {
            MessageBox.Show(this, "Sélectionne une dépense à supprimer.", "Sélection requise", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, $"Supprimer la dépense {exp.Category} de {exp.Amount:N0} FCFA ?", "Confirmation", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        try { await _api.DeleteExpenseAsync(exp.Id); await LoadAsync(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Suppression impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PressingPro", "Exports");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"caisse-{_current.Date:yyyyMMdd}.csv");
        var sb = new StringBuilder();
        sb.AppendLine($"Rapport caisse du;{_current.Date:yyyy-MM-dd}");
        sb.AppendLine($"Encaissements du jour;{_current.CollectedToday:0.##}");
        sb.AppendLine($"Depenses du jour;{_current.ExpensesToday:0.##}");
        sb.AppendLine($"Solde theorique;{_current.TheoreticalCash:0.##}");
        sb.AppendLine($"Total impayes;{_current.OutstandingTotal:0.##}");
        sb.AppendLine();
        sb.AppendLine("DEPENSES DU JOUR");
        sb.AppendLine("Heure;Categorie;Description;Montant");
        foreach (var ex in _current.Expenses)
            sb.AppendLine($"{ex.SpentAt:HH:mm};\"{ex.Category}\";\"{ex.Description.Replace("\"", "\"\"")}\";{ex.Amount:0.##}");
        sb.AppendLine();
        sb.AppendLine("TICKETS IMPAYES");
        sb.AppendLine("Ticket;Client;Total;Paye;Reste");
        foreach (var d in _current.Debts)
            sb.AppendLine($"\"{d.TicketNumber}\";\"{d.ClientName.Replace("\"", "\"\"")}\";{d.Total:0.##};{d.Paid:0.##};{d.Balance:0.##}");

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        if (MessageBox.Show(this, $"Export caisse créé :\n{path}\n\nOuvrir le fichier maintenant ?", "Export CSV", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
