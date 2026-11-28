using System.Windows;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class FinanceWindow : Window
{
    private readonly PressingDataService _data;
    private List<PressingDataService.DebtRow> _debts;
    private List<PressingDataService.PaymentHistoryEntry> _payments = [];
    private List<PressingDataService.PaymentHistoryEntry> _periodPayments = [];

    public Guid? RequestedClientId { get; private set; }

    public FinanceWindow(PressingDataService data, PressingDataService.AdminDashboard dashboard, string initialTab)
    {
        InitializeComponent();
        _data = data;
        _debts = dashboard.Debts;
        FinanceTabs.SelectedIndex = initialTab switch { "debts" => 1, "reports" => 2, _ => 0 };
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        LoadStatus.Text = "Chargement des encaissements…";
        try
        {
            var paymentsTask = _data.LoadPaymentHistoryAsync();
            var dashboardTask = _data.LoadAdminDashboardAsync();
            await Task.WhenAll(paymentsTask, dashboardTask);
            _payments = await paymentsTask;
            _debts = (await dashboardTask).Debts;
            LoadStatus.Text = $"{_payments.Count:N0} paiement(s) chargés.";
            ApplyPeriod();
            ApplyDebtFilter();
        }
        catch (Exception ex)
        {
            LoadStatus.Text = "Chargement de la caisse impossible.";
            MessageBox.Show(this, ex.Message, "Données financières indisponibles", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void ApplyPeriod_Click(object sender, RoutedEventArgs e) => ApplyPeriod();

    private void ClearPeriod_Click(object sender, RoutedEventArgs e)
    {
        FromDate.SelectedDate = null;
        ToDate.SelectedDate = null;
        ApplyPeriod();
    }

    private void ApplyPeriod()
    {
        var from = FromDate.SelectedDate?.Date;
        var through = ToDate.SelectedDate?.Date.AddDays(1);
        _periodPayments = _payments.Where(payment =>
        {
            var local = payment.PaidAt.ToLocalTime();
            return (from is null || local.Date >= from.Value)
                && (through is null || local < through.Value);
        }).ToList();

        PaymentsGrid.ItemsSource = _periodPayments;
        var total = _periodPayments.Sum(payment => payment.Amount);
        var currency = _periodPayments.FirstOrDefault()?.CurrencyCode.Trim() ?? "XAF";
        CashTotalText.Text = $"{total:N0} {currency}";
        ReportTotalText.Text = $"{total:N0} {currency}";

        DailyReportGrid.ItemsSource = _periodPayments
            .GroupBy(payment => payment.PaidAt.ToLocalTime().Date)
            .OrderByDescending(group => group.Key)
            .Select(group => new DailyReportRow(group.Key.ToString("dd/MM/yyyy"), group.Count(), group.Sum(payment => payment.Amount), currency))
            .ToList();
        MethodReportGrid.ItemsSource = _periodPayments
            .GroupBy(payment => payment.Method)
            .OrderByDescending(group => group.Sum(payment => payment.Amount))
            .Select(group => new MethodReportRow(group.Key, group.Count(), group.Sum(payment => payment.Amount), currency))
            .ToList();
        FooterStatus.Text = $"Période : {_periodPayments.Count:N0} paiement(s). Les impayés incluent le solde restant dû par client.";
    }

    private void DebtSearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ApplyDebtFilter();

    private void ApplyDebtFilter()
    {
        if (DebtsGrid is null) return;
        var query = DebtSearchInput.Text.Trim();
        var visible = _debts.Where(debt => query.Length == 0
            || debt.FullName.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        DebtsGrid.ItemsSource = visible;
        DebtTotalText.Text = $"Total impayé : {_debts.Sum(debt => debt.AmountDue):N0} FCFA · {_debts.Count:N0} client(s)";
    }

    private void Debt_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DebtsGrid.SelectedItem is not PressingDataService.DebtRow debt) return;
        RequestedClientId = debt.ClientId;
        DialogResult = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private sealed record DailyReportRow(string Day, int PaymentCount, decimal Total, string CurrencyCode)
    { public string DisplayTotal => $"{Total:N0} {CurrencyCode.Trim()}"; }

    private sealed record MethodReportRow(string Method, int PaymentCount, decimal Total, string CurrencyCode)
    { public string DisplayTotal => $"{Total:N0} {CurrencyCode.Trim()}"; }
}
