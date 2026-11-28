using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class RecordPaymentWindow : Window
{
    public Guid TicketId { get; private set; }
    public decimal Amount { get; private set; }
    public string Method { get; private set; } = "Cash";

    public RecordPaymentWindow(PressingDataService.ClientRow client,
        IReadOnlyList<PressingDataService.TicketRow> tickets,
        PressingDataService.ClientBalance balance)
    {
        InitializeComponent();
        ClientNameText.Text = client.FullName;
        TicketCombo.ItemsSource = tickets;
        TicketCombo.SelectedIndex = 0;
        BalanceText.Text = $"Solde total du client : {balance.Balance:N0} FCFA. Le montant sera vérifié par Supabase par rapport au solde du ticket.";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (TicketCombo.SelectedItem is not PressingDataService.TicketRow ticket)
        {
            MessageBox.Show(this, "Sélectionne le ticket à régler.", "Ticket manquant", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!decimal.TryParse(AmountInput.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount)
            && !decimal.TryParse(AmountInput.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
        {
            MessageBox.Show(this, "Saisis un montant valide.", "Montant incorrect", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (amount <= 0)
        {
            MessageBox.Show(this, "Le montant doit être supérieur à zéro.", "Montant incorrect", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        TicketId = ticket.Id;
        Amount = amount;
        Method = (MethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
