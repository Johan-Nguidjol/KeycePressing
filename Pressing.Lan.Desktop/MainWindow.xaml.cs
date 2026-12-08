using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre principale du tableau de bord : vue d'ensemble des tickets, clients et raccourcis.

/// </summary>

public partial class MainWindow : Window
{
    private readonly PressingApiClient _api;
    private readonly ObservableCollection<ClientRecord> _clients = [];
    private readonly Dictionary<Button, (string Label,string Icon)> _navigation = new();
    private readonly List<Window> _openWindows = [];
    private List<ClientRecord> _allClients = [];
    private StaffSession _session;
    private bool _sidebarCollapsed;
    private bool _sidebarManuallyChanged;
    private bool _uiInitialized;

    public MainWindow(PressingApiClient api, StaffSession session)
    {
        InitializeComponent();
        _api=api;_session=session;UserNameText.Text=session.FullName;ApplyRole();ServerText.Text="Réseau local · "+api.ServerUrl;ClientsGrid.ItemsSource=_clients;
        AddNavigation(DashboardButton,"Accueil","⌂");AddNavigation(ClientsNavButton,"Clients","♧");AddNavigation(NewDepositButton,"Nouveau dépôt","＋");AddNavigation(OrdersNavButton,"Commandes","▤");AddNavigation(PickupNavButton,"Ramassages web","⛟");AddNavigation(ItemsNavButton,"Suivi des vêtements","♧");AddNavigation(PhotoSearchButton,"Rechercher par photo","⌕");AddNavigation(PaymentsNavButton,"Paiements","▣");AddNavigation(FinanceButton,"Caisse","▤");AddNavigation(TariffsButton,"Prestations et tarifs","◇");AddNavigation(EmployeesButton,"Employés","♙");AddNavigation(StatisticsButton,"Statistiques","▥");AddNavigation(AssistantButton,"Assistant pressing","✧");AddNavigation(NotificationsNavButton,"Notifications","♢");AddNavigation(HistoryNavButton,"Historique","◷");AddNavigation(SettingsButton,"Paramètres","⚙");AddNavigation(AboutButton,"À propos","ⓘ");
        Loaded+=async(_,_)=>{_uiInitialized=true;ApplyResponsiveLayout();await LoadClientsAsync();await LoadDashboardAsync();await UpdateAdminSelectionAsync();};
    }

    private void AddNavigation(Button button,string label,string icon){_navigation[button]=(label,icon);button.ToolTip=label;}
    private void ApplyRole()
    {
        UserRoleText.Text=_session.IsAdmin?"Administrateur":"Employé";
        TariffsButton.IsEnabled=FinanceButton.IsEnabled=EmployeesButton.IsEnabled=StatisticsButton.IsEnabled=SettingsButton.IsEnabled=_session.IsAdmin;
        FinanceCardsPanel.Visibility=RevenuePanel.Visibility=_session.IsAdmin?Visibility.Visible:Visibility.Collapsed;
        ReadyKpiCard.Visibility=_session.IsAdmin?Visibility.Collapsed:Visibility.Visible;
    }

    private void MainWindow_SizeChanged(object sender,SizeChangedEventArgs e){if(_uiInitialized)ApplyResponsiveLayout();}
    private void ApplyResponsiveLayout()
    {
        if(ActualWidth<1080)SetSidebarCollapsed(true);else if(!_sidebarManuallyChanged)SetSidebarCollapsed(false);
    }
    private void SetSidebarCollapsed(bool collapsed)
    {
        _sidebarCollapsed=collapsed;SidebarColumn.Width=new GridLength(collapsed?68:205);SidebarLogo.Visibility=collapsed?Visibility.Collapsed:Visibility.Visible;CompactLogo.Visibility=collapsed?Visibility.Visible:Visibility.Collapsed;
        foreach(var (button,info) in _navigation){button.Content=collapsed?info.Icon:"  "+info.Icon+"   "+info.Label;button.HorizontalContentAlignment=collapsed?HorizontalAlignment.Center:HorizontalAlignment.Left;button.Padding=collapsed?new Thickness(4):new Thickness(11,4,11,4);}
    }
    private void ToggleSidebar_Click(object sender,RoutedEventArgs e){_sidebarManuallyChanged=true;SetSidebarCollapsed(!_sidebarCollapsed);}
    private void UserMenu_Click(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu();var about=new MenuItem{Header="À propos de Keyce Pressing"};about.Click+=(_,_)=>About_Click(sender,e);var logout=new MenuItem{Header="Se déconnecter"};logout.Click+=Logout_Click;menu.Items.Add(about);menu.Items.Add(new Separator());menu.Items.Add(logout);menu.PlacementTarget=sender as UIElement;menu.IsOpen=true;
    }

    private async Task LoadClientsAsync()
    {
        try{_allClients=await _api.LoadClientsAsync();ApplyFilter();ClientCountText.Text=_allClients.Count.ToString("N0",CultureInfo.GetCultureInfo("fr-FR"));ConnectionStatusText.Text="Connectée";}
        catch(Exception ex){ConnectionStatusText.Text="Indisponible";MessageBox.Show(this,ex.Message,"Chargement des clients",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private void ApplyFilter()
    {
        var q=SearchInput.Text.Trim();var result=string.IsNullOrWhiteSpace(q)?_allClients:_allClients.Where(x=>x.FullName.Contains(q,StringComparison.CurrentCultureIgnoreCase)||x.PhoneNumber.Contains(q,StringComparison.OrdinalIgnoreCase)||(x.WhatsAppNumber?.Contains(q,StringComparison.OrdinalIgnoreCase)??false)||(x.Email?.Contains(q,StringComparison.OrdinalIgnoreCase)??false)).ToList();_clients.Clear();foreach(var client in result)_clients.Add(client);
    }
    private async void Refresh_Click(object sender,RoutedEventArgs e){await LoadClientsAsync();await LoadDashboardAsync();}
    private void SearchInput_TextChanged(object sender,TextChangedEventArgs e)=>ApplyFilter();
    private void SearchInput_KeyDown(object sender,KeyEventArgs e){if(e.Key==Key.Enter){ShowClientsPage();ClientsGrid.Focus();}}
    private async void NewClient_Click(object sender,RoutedEventArgs e)=>await EditClientAsync(null);
    private async void NewClientQuick_Click(object sender,RoutedEventArgs e){ShowClientsPage();await EditClientAsync(null);}
    private async void EditClient_Click(object sender,RoutedEventArgs e){if(ClientsGrid.SelectedItem is not ClientRecord client){MessageBox.Show(this,"Sélectionne un client.");return;}await EditClientAsync(client);}
    private async Task EditClientAsync(ClientRecord? client)
    {
        var dialog=new ClientEditWindow(client){Owner=this};if(dialog.ShowDialog()!=true)return;
        try{await _api.SaveClientAsync(client,dialog.Client);await LoadClientsAsync();ShowClientsPage();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Enregistrement impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private async void DeleteClient_Click(object sender,RoutedEventArgs e)
    {
        if(ClientsGrid.SelectedItem is not ClientRecord client){MessageBox.Show(this,"Sélectionne un client.");return;}
        if(MessageBox.Show(this,$"Supprimer la fiche de {client.FullName} ?","Confirmation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try{await _api.DeleteClientAsync(client.Id);await LoadClientsAsync();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Suppression impossible",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private async Task UpdateAdminSelectionAsync()
    {
        try{var status=await _api.IsSetupRequiredAsync();ClaimAdminButton.Visibility=status.Required&&!_session.IsAdmin?Visibility.Visible:Visibility.Collapsed;}catch{ClaimAdminButton.Visibility=Visibility.Collapsed;}
    }
    private async void ClaimAdmin_Click(object sender,RoutedEventArgs e)
    {
        if(MessageBox.Show(this,"Désigner ton compte comme seul administrateur du pressing ? Les autres comptes seront employés.","Rôle administrateur",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        try{_session=await _api.ClaimFirstAdminAsync();ApplyRole();ClaimAdminButton.Visibility=Visibility.Collapsed;MessageBox.Show(this,"Le rôle administrateur a été attribué à ton compte.","Administrateur configuré",MessageBoxButton.OK,MessageBoxImage.Information);}catch(Exception ex){MessageBox.Show(this,ex.Message,"Attribution impossible",MessageBoxButton.OK,MessageBoxImage.Warning);await UpdateAdminSelectionAsync();}
    }
    private async void ClientsGrid_SelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(ClientsGrid.SelectedItem is not ClientRecord client){SelectedClientNameText.Text="Sélectionne un client";SelectedClientPhoneText.Text="Téléphone —";SelectedClientWhatsAppText.Text="WhatsApp —";ClientTicketCountText.Text=ClientBalanceText.Text="—";ClientPaymentHistoryText.Text="Total facturé : — FCFA\nTotal payé : — FCFA";ClientLoyaltyText.Text="Fidélité : — pts · Avoir : — FCFA";ClientLoyaltyButton.IsEnabled=false;ClientDebtButton.IsEnabled=false;return;}
        SelectedClientNameText.Text=client.FullName;SelectedClientPhoneText.Text="Téléphone : "+client.PhoneNumber;SelectedClientWhatsAppText.Text="WhatsApp : "+(string.IsNullOrWhiteSpace(client.WhatsAppNumber)?"—":client.WhatsAppNumber);
        ClientLoyaltyButton.IsEnabled=true;
        try{var s=await _api.LoadClientSummaryAsync(client.Id);ClientTicketCountText.Text=s.TicketCount.ToString("N0");ClientBalanceText.Text=s.Balance.ToString("N0")+" FCFA";ClientPaymentHistoryText.Text="Total facturé : "+s.TotalBilled.ToString("N0")+" FCFA\nTotal payé : "+s.TotalPaid.ToString("N0")+" FCFA";ClientLoyaltyText.Text=$"Fidélité : {s.LoyaltyPoints:N0} pts · Avoir : {s.CreditBalance:N0} FCFA";ClientDebtButton.IsEnabled=s.Balance>0;}catch{ClientTicketCountText.Text="—";ClientBalanceText.Text="— FCFA";ClientLoyaltyText.Text="Fidélité : —";ClientDebtButton.IsEnabled=false;}
    }

    private async Task<CreateTicketItemRequest[]> PrepareOrderItemsWithPhotosAsync(IReadOnlyList<NewOperationItem> items)
    {
        var list = new List<CreateTicketItemRequest>(items.Count);
        foreach (var x in items)
        {
            string? photoPath = null;
            if (!string.IsNullOrWhiteSpace(x.LocalPhotoPath) && System.IO.File.Exists(x.LocalPhotoPath))
                photoPath = await _api.UploadItemPhotoAsync(x.LocalPhotoPath);
            list.Add(new CreateTicketItemRequest(x.Category, x.Description, x.Quantity, x.UnitPrice, x.ExpectedPickupAt.Date, x.PhotoHash, x.Treatments, photoPath));
        }
        return list.ToArray();
    }

    private async void NewOperation_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var clients = await _api.LoadClientsAsync();
            if (clients.Count == 0)
            {
                MessageBox.Show(this, "Crée d’abord une fiche client avant d’enregistrer un ticket.", "Aucun client", MessageBoxButton.OK, MessageBoxImage.Information);
                ShowClientsPage();
                return;
            }
            await OpenNewDepositWindowAsync(clients, ClientsGrid.SelectedItem as ClientRecord, showDashboardAfter: true);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Création du ticket impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void ClientNewOperation_Click(object sender, RoutedEventArgs e)
    {
        if (ClientsGrid.SelectedItem is not ClientRecord client)
        {
            MessageBox.Show(this, "Sélectionne d’abord un client.", "Client requis", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try { await OpenNewDepositWindowAsync(_allClients, client, showDashboardAfter: false); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Création du dépôt impossible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async Task OpenNewDepositWindowAsync(IReadOnlyList<ClientRecord> clients, ClientRecord? preselectedClient, bool showDashboardAfter)
    {
        var tariffs = await _api.LoadTariffsAsync();
        var settings = await _api.LoadPressingSettingsAsync();
        OpenNonModalWindow(
            () => new NewOperationWindow(clients, tariffs, settings, preselectedClient, _api, async order =>
            {
                try
                {
                    if (!await EnsureClientDebtSettledAsync(order.Client)) return false;
                    var uploadedItems = await PrepareOrderItemsWithPhotosAsync(order.Items);
                    var result = await _api.CreateTicketAsync(new CreateTicketRequest(
                        order.Client.Id, order.IsExpress, order.ExpressSurcharge, order.AmountPaid,
                        order.PaymentMethod, uploadedItems, order.Notes, order.DiscountAmount,
                        order.DiscountReason, order.CreditUsed));
                    var message = $"Ticket {result.TicketNumber} créé. Total : {result.Total:N0} FCFA.";
                    try
                    {
                        var documents = await TicketDocumentService.SaveBothAsync(_api, result.TicketId);
                        message += $"\n\nPDF : {documents.PdfPath}\nWord : {documents.WordPath}";
                    }
                    catch (Exception documentError)
                    {
                        message += $"\n\nLe ticket est enregistré, mais les documents n’ont pas pu être créés : {documentError.Message}";
                    }
                    MessageBox.Show(this, message, "Commande enregistrée", MessageBoxButton.OK, MessageBoxImage.Information);
                    await LoadClientsAsync();
                    if (preselectedClient is not null) await RefreshClientSummaryAsync(preselectedClient);
                    await LoadDashboardAsync();
                    if (showDashboardAfter) ShowDashboardPage();
                    return true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "Création du ticket impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
            }),
            allowMultiple: true);
    }

    private async Task<bool> EnsureClientDebtSettledAsync(ClientRecord client)
    {
        var summary=await _api.LoadClientSummaryAsync(client.Id);if(summary.Balance<=0)return true;var answer=MessageBox.Show(this,client.FullName+" a encore "+summary.Balance.ToString("N0")+" FCFA à payer sur une ancienne commande. Régler cette dette avant de créer le nouveau ticket ?","Ancienne commande impayée",MessageBoxButton.YesNo,MessageBoxImage.Warning);if(answer!=MessageBoxResult.Yes)return false;
        new ClientDebtWindow(_api,client){Owner=this}.ShowDialog();var refreshed=await _api.LoadClientSummaryAsync(client.Id);if(refreshed.Balance>0){MessageBox.Show(this,"Le solde n’est pas encore réglé. Aucun nouveau ticket n’a été créé.","Paiement restant",MessageBoxButton.OK,MessageBoxImage.Information);return false;}return true;
    }
    private void ClientLoyalty_Click(object sender,RoutedEventArgs e){if(ClientsGrid.SelectedItem is not ClientRecord c)return;OpenNonModalWindow(()=>new ClientLoyaltyWindow(_api,c),allowMultiple:true,onClosed:()=>RefreshClientSummaryAsync(c));}
    private void ClientDebt_Click(object sender,RoutedEventArgs e){if(ClientsGrid.SelectedItem is not ClientRecord c)return;OpenNonModalWindow(()=>new ClientDebtWindow(_api,c),allowMultiple:true,onClosed:()=>RefreshClientSummaryAsync(c));}
    private async Task RefreshClientSummaryAsync(ClientRecord c){try{var s=await _api.LoadClientSummaryAsync(c.Id);ClientBalanceText.Text=s.Balance.ToString("N0")+" FCFA";ClientTicketCountText.Text=s.TicketCount.ToString("N0");ClientPaymentHistoryText.Text="Total facturé : "+s.TotalBilled.ToString("N0")+" FCFA\nTotal payé : "+s.TotalPaid.ToString("N0")+" FCFA";ClientLoyaltyText.Text=$"Fidélité : {s.LoyaltyPoints:N0} pts · Avoir : {s.CreditBalance:N0} FCFA";ClientDebtButton.IsEnabled=s.Balance>0;}catch{ClientDebtButton.IsEnabled=false;}}

    private async Task LoadDashboardAsync()
    {
        try
        {
            var dashboard=await _api.LoadDashboardAsync();ClientCountText.Text=dashboard.Clients.ToString("N0");TicketsTodayText.Text=dashboard.TicketsToday.ToString("N0");ProcessingText.Text=dashboard.ProcessingItems.ToString("N0");ReadyText.Text=dashboard.ReadyItems.ToString("N0");OverdueText.Text=dashboard.OverdueItems.ToString("N0");
            var tickets=await _api.LoadTicketsAsync();RecentTicketsGrid.ItemsSource=tickets.Take(7).ToList();var items=await _api.LoadItemsAsync();var grouped=items.GroupBy(x=>x.Category).Select(g=>new{g.Key,Count=g.Sum(x=>x.Quantity)}).OrderByDescending(x=>x.Count).Take(5).ToList();var maxItems=grouped.Select(x=>x.Count).DefaultIfEmpty().Max();ServicesItems.ItemsSource=grouped.Select(x=>new CategoryCard(x.Key,maxItems==0?0:(double)x.Count/maxItems*100,x.Count.ToString("N0"))).ToList();
            var notes=items.Where(x=>x.Status=="Ready"||(x.Status!="PickedUp"&&x.ExpectedPickupAt.Date<DateTime.Today)).OrderBy(x=>x.Status=="Ready"?0:1).ThenBy(x=>x.ExpectedPickupAt).Take(5).Select(x=>new NotificationCard(x.TicketNumber+" · "+x.ClientName+" — "+(x.Status=="Ready"?"prêt à récupérer":"en retard"),x.Status=="Ready"?Brushes.SeaGreen:Brushes.IndianRed)).ToList();
            try
            {
                var pickups = await _api.LoadPickupRequestsAsync();
                var pendingPickups = pickups.Where(p => p.Status is "Pending" or "Scheduled" or "PickedUpByCourier").ToList();
                _navigation[PickupNavButton] = (pendingPickups.Count > 0 ? $"Ramassages web ({pendingPickups.Count})" : "Ramassages web", "⛟");
                SetSidebarCollapsed(_sidebarCollapsed);
                foreach (var p in pendingPickups.Take(3))
                    notes.Insert(0, new NotificationCard($"Web {p.RequestCode} · {p.CustomerName} — {p.DisplayStatus}", Brushes.RoyalBlue));
            }
            catch { }
            NotificationsItems.ItemsSource=notes.Take(6).ToList();NotificationCountText.Text=notes.Count.ToString("N0");
            if(_session.IsAdmin){var stats=await _api.LoadStatsAsync(7);var max=stats.DailySeries.Select(x=>x.Collected).DefaultIfEmpty().Max();DashboardCollectedText.Text=(stats.DailySeries.LastOrDefault()?.Collected??0m).ToString("N0")+" FCFA";RevenueItems.ItemsSource=stats.DailySeries.Select(x=>new RevenueCard(x.Date.ToString("ddd",CultureInfo.GetCultureInfo("fr-FR")),max==0?0:(double)(x.Collected/max*100),x.Collected.ToString("N0"))).ToList();}
            ConnectionStatusText.Text="Base connectée";
        }
        catch{ConnectionStatusText.Text="Données non actualisées";}
    }
    private sealed record CategoryCard(string Name,double Percent,string CountLabel);
    private sealed record RevenueCard(string DayLabel,double Percent,string AmountLabel);
    private sealed record NotificationCard(string Message,Brush Color);

    private async void Dashboard_Click(object sender,RoutedEventArgs e)=>await ShowDashboardPageAsync();
    private void ShowDashboardPage(){DashboardPanel.Visibility=Visibility.Visible;ClientSection.Visibility=Visibility.Collapsed;PageTitleText.Text="⌂  Accueil";MainScrollViewer.ScrollToTop();}
    private async Task ShowDashboardPageAsync(){ShowDashboardPage();await LoadDashboardAsync();}
    private void ClientsNavigation_Click(object sender,RoutedEventArgs e)=>ShowClientsPage();
    private void ShowClientsPage(){DashboardPanel.Visibility=Visibility.Collapsed;ClientSection.Visibility=Visibility.Visible;PageTitleText.Text="♧  Clients";MainScrollViewer.ScrollToTop();_ = LoadClientsAsync();}
    private void FocusSearch_Click(object sender,RoutedEventArgs e){ShowClientsPage();SearchInput.Focus();}
    private void PhotoSearch_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new PhotoSearchWindow(_api));
    private void Orders_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new TicketOrdersWindow(_api),onClosed:LoadDashboardAsync);
    private void PickupRequests_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new PickupRequestsWindow(_api),onClosed:async()=>{await LoadClientsAsync();await LoadDashboardAsync();});
    private void ManageItems_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new ItemStatusWindow(_api),onClosed:LoadDashboardAsync);
    private void History_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new HistoryWindow(_api));
    private void Tariffs_Click(object sender,RoutedEventArgs e){if(_session.IsAdmin)OpenNonModalWindow(()=>new TariffWindow(_api));}
    private void Finance_Click(object sender,RoutedEventArgs e){if(_session.IsAdmin)OpenNonModalWindow(()=>new FinanceWindow(_api),onClosed:LoadDashboardAsync);}
    private void Payments_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new PaymentsWindow(_api),onClosed:LoadDashboardAsync);
    private void Employees_Click(object sender,RoutedEventArgs e){if(_session.IsAdmin)OpenNonModalWindow(()=>new EmployeesWindow(_api));}
    private void Statistics_Click(object sender,RoutedEventArgs e){if(_session.IsAdmin)OpenNonModalWindow(()=>new StatisticsWindow(_api));}
    private void Assistant_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new AssistantWindow(_api));
    private void Notifications_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new ItemStatusWindow(_api),onClosed:LoadDashboardAsync);
    private void Settings_Click(object sender,RoutedEventArgs e){if(_session.IsAdmin)OpenNonModalWindow(()=>new SettingsWindow(_api));}
    private void About_Click(object sender,RoutedEventArgs e)=>OpenNonModalWindow(()=>new AboutWindow());
    private async void Logout_Click(object sender,RoutedEventArgs e){CloseAllChildWindows();try{await _api.LogoutAsync();}catch{} var login=new LoginWindow();login.Show();Close();}

    private void OpenNonModalWindow<TWindow>(Func<TWindow> factory, bool allowMultiple = false, Func<Task>? onClosed = null)
        where TWindow : Window
    {
        if (!allowMultiple)
        {
            var existing = _openWindows.OfType<TWindow>().FirstOrDefault();
            if (existing is not null)
            {
                if (existing.WindowState == WindowState.Minimized)
                    existing.WindowState = WindowState.Normal;
                existing.Activate();
                return;
            }
        }

        var window = factory();
        _openWindows.Add(window);
        window.Closed += async (_, _) =>
        {
            _openWindows.Remove(window);
            if (onClosed is not null)
                await onClosed();
        };
        window.Show();
    }

    private void CloseAllChildWindows()
    {
        foreach (var window in _openWindows.ToList())
        {
            try { window.Close(); } catch { }
        }
        _openWindows.Clear();
    }

    protected override void OnClosed(EventArgs e)
    {
        CloseAllChildWindows();
        base.OnClosed(e);
    }
}
