using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

public partial class AssistantWindow : Window
{
    private readonly PressingApiClient _api;
    private readonly ObservableCollection<ChatBubbleItem> _bubbles = [];
    private readonly List<AssistantChatTurnRecord> _history = [];
    private string? _lastAiReply;

    public AssistantWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
        ChatMessagesList.ItemsSource = _bubbles;
        _bubbles.Add(ChatBubbleItem.FromAssistant(
            "Assistant IA prêt",
            "Pose-moi une question sur l'activité du pressing (retards, commandes prêtes, impayés, rentabilité) ou clique sur une suggestion ci-dessus."));
        Loaded += async (_, _) => await LoadAsync();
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

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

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
            var response = await _api.AskAssistantAsync(question, _history);
            _history.Add(new AssistantChatTurnRecord("user", question));
            _history.Add(new AssistantChatTurnRecord("assistant", response.Reply));
            _lastAiReply = response.Reply;
            _bubbles.Add(ChatBubbleItem.FromAssistant($"Assistant IA ({response.Model})", response.Reply));
            ChatScroll.ScrollToEnd();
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

    private sealed record ChatBubbleItem(
        string SenderLabel,
        string Content,
        Brush BubbleBackground,
        Brush BubbleBorder,
        Brush HeaderForeground,
        Brush TextForeground,
        Thickness BubbleMargin,
        HorizontalAlignment BubbleAlignment)
    {
        public static ChatBubbleItem FromUser(string content) => new(
            "Vous",
            content,
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#153D71")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#153D71")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CFE0F7")),
            Brushes.White,
            new Thickness(60, 0, 0, 8),
            HorizontalAlignment.Right);

        public static ChatBubbleItem FromAssistant(string title, string content) => new(
            title,
            content,
            Brushes.White,
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D7E2F0")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#19865F")),
            new SolidColorBrush((Color)ColorConverter.ConvertFromString("#142B4F")),
            new Thickness(0, 0, 60, 8),
            HorizontalAlignment.Left);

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
