using System.Globalization;
using System.Windows;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de gestion des points de fidélité et du crédit client.

/// </summary>

public partial class ClientLoyaltyWindow : Window
{
    private readonly PressingApiClient _api;
    private readonly ClientRecord _client;

    public ClientLoyaltyWindow(PressingApiClient api, ClientRecord client)
    {
        InitializeComponent();
        _api = api;
        _client = client;
        ClientNameText.Text = client.FullName;
        AdminCreditPanel.Visibility = _api.Session?.IsAdmin == true ? Visibility.Visible : Visibility.Collapsed;
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        try
        {
            var s = await _api.LoadClientSummaryAsync(_client.Id);
            Apply(s.LoyaltyPoints, s.CreditBalance);
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void Apply(int points, decimal credit)
    {
        PointsText.Text = $"{points:N0} pts";
        CreditText.Text = $"{credit:N0} FCFA";
        RedeemButton.IsEnabled = points >= 100;
    }

    private async void Redeem_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var res = await _api.UpdateClientCreditAsync(_client.Id, "RedeemPoints", pointsToRedeem: 100, reason: "Conversion fidélité");
            Apply(res.LoyaltyPoints, res.CreditBalance);
            StatusText.Text = "100 points convertis en 1 000 FCFA d'avoir.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Conversion impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void AddCredit_Click(object sender, RoutedEventArgs e)
    {
        if (!decimal.TryParse(AmountInput.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) &&
            !decimal.TryParse(AmountInput.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount) || amount <= 0)
        {
            MessageBox.Show(this, "Saisis un montant valide.", "Montant invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            var res = await _api.UpdateClientCreditAsync(_client.Id, "AddCredit", amount: amount, reason: ReasonInput.Text.Trim());
            AmountInput.Clear();
            Apply(res.LoyaltyPoints, res.CreditBalance);
            StatusText.Text = $"Avoir de {amount:N0} FCFA ajouté.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Opération impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
