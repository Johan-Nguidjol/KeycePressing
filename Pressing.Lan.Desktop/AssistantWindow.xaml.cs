using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de l'assistant IA intégré pour interroger les données et exécuter des actions.

/// </summary>

public partial class AssistantWindow : Window
{
    private readonly PressingApiClient _api;
    private readonly ObservableCollection<ChatBubbleItem> _bubbles = [];
    private readonly ObservableCollection<AssistantConversationSummaryRecord> _conversations = [];
    private readonly List<AssistantChatTurnRecord> _history = [];
    private Guid? _activeConversationId;
    private string? _lastAiReply;
    private bool _historyVisible = true;
    private bool _suppressSelectionChanged;

    public AssistantWindow(PressingApiClient api)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        Height = Math.Min(760, MaxHeight - 16);
        Width = Math.Min(1300, MaxWidth - 16);

        _api = api;
        ChatMessagesList.ItemsSource = _bubbles;
        ConversationsList.ItemsSource = _conversations;
        ResetToWelcomeConversation();
        Loaded += async (_, _) => await LoadAllAsync();
    }

    private void ResetToWelcomeConversation()
    {
        _activeConversationId = null;
        _history.Clear();
        _lastAiReply = null;
        _bubbles.Clear();
        _bubbles.Add(ChatBubbleItem.FromAssistant(
            "Agent IA prêt",
            "Demande-moi d'agir directement : chercher un client ou un ticket, envoyer un e-mail de retrait prêt, préparer des liens WhatsApp de relance, passer un ticket au statut Prêt, créer une fiche client ou planifier un ramassage."));
        _suppressSelectionChanged = true;
        ConversationsList.SelectedItem = null;
        _suppressSelectionChanged = false;
    }

    private async Task LoadAllAsync()
    {
        await Task.WhenAll(LoadAsync(), LoadConversationsAsync(_activeConversationId));
    }

    private async Task LoadAsync()
    {
        try
        {
            InsightsList.ItemsSource = await _api.LoadAssistantInsightsAsync();
            StatusText.Text = "Analyse actualisée à " + DateTime.Now.ToString("HH:mm") + ".";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }

        try
        {
            var aiStatus = await _api.LoadAssistantStatusAsync();
            if (aiStatus.Configured)
            {
                AiStatusBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E7F7F0"));
                AiStatusText.Text = $"OpenRouter connecté · Modèle actif : {aiStatus.Model}";
                AiStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F5239"));
            }
            else
            {
                AiStatusBanner.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF4E5"));
                AiStatusText.Text = "Clé OpenRouter non configurée. L'administrateur doit saisir la clé dans Paramètres > Assistant IA (OpenRouter).";
                AiStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8A4B08"));
            }
        }
        catch (Exception ex)
        {
            AiStatusText.Text = ex.Message;
        }
    }

    private async Task LoadConversationsAsync(Guid? selectId = null)
    {
        try
        {
            var list = await _api.LoadAssistantConversationsAsync();
            _suppressSelectionChanged = true;
            _conversations.Clear();
            foreach (var c in list)
                _conversations.Add(c);

            HistoryStatusText.Text = list.Count == 0
                ? "Aucune discussion enregistrée."
                : $"{list.Count} discussion(s) sauvegardée(s).";

            if (selectId is { } id && id != Guid.Empty)
                ConversationsList.SelectedItem = _conversations.FirstOrDefault(x => x.Id == id);
            _suppressSelectionChanged = false;
        }
        catch (Exception ex)
        {
            _suppressSelectionChanged = false;
            HistoryStatusText.Text = ex.Message;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAllAsync();
    private async void RefreshHistory_Click(object sender, RoutedEventArgs e) => await LoadConversationsAsync(_activeConversationId);

    private void ToggleHistory_Click(object sender, RoutedEventArgs e)
    {
        _historyVisible = !_historyVisible;
        HistoryPanel.Visibility = _historyVisible ? Visibility.Visible : Visibility.Collapsed;
        HistoryColumn.Width = _historyVisible ? new GridLength(265) : new GridLength(0);
        ToggleHistoryButton.Content = _historyVisible ? "◷ Masquer historique" : "◷ Afficher historique";
    }

    private void NewConversation_Click(object sender, RoutedEventArgs e)
    {
        ResetToWelcomeConversation();
        QuestionInput.Focus();
    }

    private async void ConversationsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionChanged) return;
        if (ConversationsList.SelectedItem is not AssistantConversationSummaryRecord selected) return;
        if (selected.Id == _activeConversationId) return;

        try
        {
            var detail = await _api.LoadAssistantConversationAsync(selected.Id);
            _activeConversationId = detail.Id;
            _history.Clear();
            _bubbles.Clear();
            _lastAiReply = null;

            foreach (var msg in detail.Messages)
            {
                if (string.Equals(msg.Role, "user", StringComparison.OrdinalIgnoreCase))
                {
                    _history.Add(new AssistantChatTurnRecord("user", msg.Content));
                    _bubbles.Add(ChatBubbleItem.FromUser(msg.Content));
                }
                else
                {
                    _history.Add(new AssistantChatTurnRecord("assistant", msg.Content));
                    _lastAiReply = msg.Content;
                    var title = string.IsNullOrWhiteSpace(msg.Model) ? "Agent IA" : $"Agent IA ({msg.Model})";
                    _bubbles.Add(ChatBubbleItem.FromAssistant(title, msg.Content, msg.ExecutedTools, msg.Actions));
                }
            }

            if (_bubbles.Count == 0)
                ResetToWelcomeConversation();

            ChatScroll.ScrollToEnd();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Chargement impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void DeleteConversation_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button btn || btn.Tag is not Guid id) return;
        if (MessageBox.Show(this, "Supprimer cette discussion de l'historique ?", "Confirmation", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            await _api.DeleteAssistantConversationAsync(id);
            if (_activeConversationId == id)
                ResetToWelcomeConversation();
            await LoadConversationsAsync(_activeConversationId);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Suppression impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void QuickPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string prompt)
            await SendQuestionAsync(prompt);
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendQuestionAsync(QuestionInput.Text);

    private async void QuestionInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SendQuestionAsync(QuestionInput.Text);
    }

    private void CopyLastReply_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastAiReply))
        {
            MessageBox.Show(this, "Aucune réponse IA à copier pour le moment.", "Copier", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Clipboard.SetText(_lastAiReply);
        StatusText.Text = "Réponse copiée dans le presse-papiers.";
    }

    private async Task SendQuestionAsync(string rawQuestion)
    {
        var question = rawQuestion.Trim();
        if (string.IsNullOrWhiteSpace(question)) return;

        QuestionInput.Clear();
        SendButton.IsEnabled = false;
        SendButton.Content = "Réflexion…";

        _bubbles.Add(ChatBubbleItem.FromUser(question));
        ChatScroll.ScrollToEnd();

        try
        {
            var response = await _api.AskAssistantAsync(question, _history, _activeConversationId);
            if (response.ConversationId is { } convId && convId != Guid.Empty)
                _activeConversationId = convId;

            _history.Add(new AssistantChatTurnRecord("user", question));
            _history.Add(new AssistantChatTurnRecord("assistant", response.Reply));
            _lastAiReply = response.Reply;
            _bubbles.Add(ChatBubbleItem.FromAssistant(
                $"Agent IA ({response.Model})",
                response.Reply,
                response.ExecutedTools,
                response.Actions));
            ChatScroll.ScrollToEnd();

            await LoadConversationsAsync(_activeConversationId);

            if (AutoOpenWhatsAppCheck.IsChecked == true && response.Actions is { Count: > 0 })
            {
                var whatsAppActions = response.Actions
                    .Where(a => string.Equals(a.Type, "open_whatsapp", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(a.Url))
                    .ToList();

                foreach (var wa in whatsAppActions.Take(3))
                    TryOpenActionUrl(wa.Url);

                if (whatsAppActions.Count > 3)
                    StatusText.Text = $"{whatsAppActions.Count} liens WhatsApp préparés : 3 ouverts automatiquement, clique sur les autres boutons dans la conversation.";
                else if (whatsAppActions.Count > 0)
                    StatusText.Text = $"{whatsAppActions.Count} lien(s) WhatsApp ouvert(s) automatiquement.";
            }
        }
        catch (Exception ex)
        {
            _bubbles.Add(ChatBubbleItem.FromError(ex.Message));
            ChatScroll.ScrollToEnd();
        }
        finally
        {
            SendButton.IsEnabled = true;
            SendButton.Content = "Envoyer à l'IA";
        }
    }

    private void ActionChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string url)
            TryOpenActionUrl(url);
    }

    private void TryOpenActionUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Impossible d'ouvrir le lien : {ex.Message}", "Action Agent IA", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private sealed record ChatBubbleItem(
        string SenderLabel,
        string Content,
        Brush BubbleBackground,
        Brush BubbleBorder,
        Brush HeaderForeground,
        Brush TextForeground,
        Thickness BubbleMargin,
        HorizontalAlignment BubbleAlignment,
        List<string>? ExecutedTools = null,
        List<AssistantActionRecord>? Actions = null)
    {
        public string ExecutedToolsSummary => ExecutedTools is { Count: > 0 }
            ? "⚡ Outils exécutés : " + string.Join(", ", ExecutedTools)
            : "";

        public Visibility ToolsVisibility => ExecutedTools is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ActionsVisibility => Actions is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

        public static ChatBubbleItem FromUser(string content) => new(
            "Vous",
            content,
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#153D71")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#153D71")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CFE0F7")),
            Brushes.White,
            new Thickness(60, 0, 0, 8),
            HorizontalAlignment.Right);

        public static ChatBubbleItem FromAssistant(
            string title,
            string content,
            List<string>? executedTools = null,
            List<AssistantActionRecord>? actions = null) => new(
            title,
            content,
            Brushes.White,
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D7E2F0")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#19865F")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#142B4F")),
            new Thickness(0, 0, 60, 8),
            HorizontalAlignment.Left,
            executedTools,
            actions);

        public static ChatBubbleItem FromError(string message) => new(
            "Erreur Assistant",
            message,
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FDECEF")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E5A3AD")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#AC3B4C")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7A1F2D")),
            new Thickness(0, 0, 40, 8),
            HorizontalAlignment.Left);
    }
}
