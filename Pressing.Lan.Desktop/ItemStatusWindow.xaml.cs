using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de mise à jour du statut d'avancement des articles.

/// </summary>

public partial class ItemStatusWindow : Window
{
    private readonly PressingApiClient _api;
    private List<ItemStatusRecord> _items = [];
    public ItemStatusWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) => await LoadItemsAsync();
    }
    private async Task LoadItemsAsync()
    {
        try { _items = await _api.LoadItemsAsync(); ItemsGrid.ItemsSource = _items; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Articles indisponibles", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void ItemsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is not ItemStatusRecord selected) { ViewPhotoButton.IsEnabled=false;MarkTicketReadyButton.IsEnabled=false;NotifyReadyButton.IsEnabled=false;NotifyEmailButton.IsEnabled=false; return; }
        ViewPhotoButton.IsEnabled=selected.HasPhoto;
        var ready=selected.Status=="Ready"&&_items.Where(x=>x.TicketId==selected.TicketId).All(x=>x.Status=="Ready");
        MarkTicketReadyButton.IsEnabled=_items.Any(x=>x.TicketId==selected.TicketId&&x.Status is "Deposited" or "InProgress");
        NotifyReadyButton.IsEnabled=ready;NotifyEmailButton.IsEnabled=ready&&!string.IsNullOrWhiteSpace(selected.Email);
        StatusCombo.SelectedValue = selected.Status;
        foreach (ComboBoxItem item in StatusCombo.Items)
            if (string.Equals(item.Tag?.ToString(), selected.Status, StringComparison.Ordinal)) { StatusCombo.SelectedItem = item; break; }
    }
    private void ViewPhoto_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is not ItemStatusRecord selected || !selected.HasPhoto) return;
        new PhotoViewerWindow(_api, selected.Id, $"{selected.TicketNumber} · {selected.Category} ({selected.ClientName})").Show();
    }
    private async void SaveStatus_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is not ItemStatusRecord selected || StatusCombo.SelectedItem is not ComboBoxItem status)
        {
            MessageBox.Show(this, "Sélectionne un article et son nouveau statut.", "Sélection requise", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var nextStatus=status.Tag?.ToString()??"Deposited";
        try
        {
            var updateResult=await _api.UpdateItemStatusAsync(selected.Id,nextStatus);
            await LoadItemsAsync();
            if(nextStatus=="Ready"&&selected.Status!="Ready"&&updateResult.TicketReady)
            {
                await PromptOrConfirmReadyAlertAsync(selected, updateResult);
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Mise à jour impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private async void MarkTicketReady_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is not ItemStatusRecord selected) return;
        try
        {
            var updateResult = await _api.MarkTicketReadyAsync(selected.TicketId);
            await LoadItemsAsync();
            if (updateResult.TicketReady)
                await PromptOrConfirmReadyAlertAsync(selected, updateResult);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Action impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private async Task PromptOrConfirmReadyAlertAsync(ItemStatusRecord selected, ItemStatusUpdateResult updateResult)
    {
        var autoLine = updateResult.AutoEmailSent
            ? "✓ " + (updateResult.AutoEmailInfo ?? "Alerte e-mail envoyée automatiquement au client.")
            : !string.IsNullOrWhiteSpace(updateResult.AutoEmailInfo)
                ? "ℹ " + updateResult.AutoEmailInfo
                : "";
        var choice = MessageBox.Show(this,
            $"Tous les articles de la commande {selected.TicketNumber} sont prêts !\n{autoLine}\n\nVeux-tu aussi ouvrir WhatsApp pour prévenir {selected.ClientName} ?",
            "Commande prête",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);
        if (choice == MessageBoxResult.Yes) await OpenWhatsAppAsync(selected);
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadItemsAsync();
    private async void NotifyReady_Click(object sender,RoutedEventArgs e)
    {
        if(ItemsGrid.SelectedItem is not ItemStatusRecord selected||!_items.Where(x=>x.TicketId==selected.TicketId).Any()||_items.Where(x=>x.TicketId==selected.TicketId).Any(x=>x.Status!="Ready"))return;
        await OpenWhatsAppAsync(selected);
    }
    private async void NotifyEmail_Click(object sender,RoutedEventArgs e)
    {
        if(ItemsGrid.SelectedItem is not ItemStatusRecord selected||string.IsNullOrWhiteSpace(selected.Email)||!_items.Where(x=>x.TicketId==selected.TicketId).Any()||_items.Where(x=>x.TicketId==selected.TicketId).Any(x=>x.Status!="Ready"))return;
        await SendEmailAsync(selected);
    }
    private async Task SendEmailAsync(ItemStatusRecord item)
    {
        if(!System.Net.Mail.MailAddress.TryCreate(item.Email,out _)){MessageBox.Show(this,"L’adresse e-mail du client est invalide. Corrige sa fiche client avant l’envoi.","E-mail invalide",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
        try{var receipt=await _api.LoadTicketReceiptAsync(item.TicketId);await _api.SendTicketReadyEmailAsync(item.TicketId);var due=receipt.Balance>0?"solde à régler au retrait : "+receipt.Balance.ToString("N0")+" "+receipt.CurrencyCode:"commande déjà réglée";MessageBox.Show(this,"E-mail remis à iCloud pour "+item.Email+" ("+due+").","Notification envoyée",MessageBoxButton.OK,MessageBoxImage.Information);}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Envoi e-mail impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private async Task OpenWhatsAppAsync(ItemStatusRecord item)
    {
        var phone=string.IsNullOrWhiteSpace(item.WhatsAppNumber)?item.PhoneNumber:item.WhatsAppNumber;
        var digits=new string(phone.Where(char.IsDigit).ToArray());
        if(digits.Length<8||digits.Length>15){MessageBox.Show(this,"Le numéro WhatsApp du client est manquant ou invalide. Enregistre-le au format international (ex. +237...).","Numéro WhatsApp",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
        var articles=string.Join(", ",_items.Where(x=>x.TicketId==item.TicketId).GroupBy(x=>x.Category).Select(group=>group.Sum(x=>x.Quantity)+" "+group.Key));
        try
        {
            var receipt=await _api.LoadTicketReceiptAsync(item.TicketId);
            var due=receipt.Balance>0?"Solde restant à régler au retrait : "+receipt.Balance.ToString("N0")+" "+receipt.CurrencyCode+".":"Votre commande est déjà réglée.";
            var message="Bonjour "+item.ClientName+", votre commande "+item.TicketNumber+" est prête : "+articles+". "+due+" Vous pouvez venir la retirer au pressing. Merci.";
            var url="https://wa.me/"+digits+"?text="+Uri.EscapeDataString(message);Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
        }
        catch(Exception ex){MessageBox.Show(this,"Impossible de préparer le message WhatsApp : "+ex.Message,"WhatsApp",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}
