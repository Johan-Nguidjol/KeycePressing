using System.Net.Http;
using System.Net.Mail;
using System.Windows;
using System.Windows.Media;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class LoginWindow : Window
{
    private readonly SupabaseAuthService _authService = new();

    public LoginWindow()
    {
        InitializeComponent();
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        var email = EmailInput.Text.Trim();
        var password = PasswordInput.Password;

        if (!IsValidEmail(email))
        {
            ShowFeedback("Veuillez saisir une adresse e-mail valide.", isError: true);
            EmailInput.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            ShowFeedback("Veuillez saisir votre mot de passe.", isError: true);
            PasswordInput.Focus();
            return;
        }

        SignInButton.IsEnabled = false;
        SignInButton.Content = "Connexion…";
        ShowFeedback("Connexion à votre compte Supabase…", isError: false);

        try
        {
            var result = await _authService.SignInAsync(email, password);
            if (!result.Succeeded)
            {
                ShowFeedback(result.Message, isError: true);
                return;
            }

            var profile = await _authService.GetStaffProfileAsync(result.AccessToken!, result.UserId!.Value);
            if (profile is null || !profile.IsActive)
            {
                SupabaseSession.AccessToken = null;
                ShowFeedback("Ce compte n’est pas activé dans l’application. Contactez l’administrateur.", isError: true);
                return;
            }

            SupabaseSession.AccessToken = result.AccessToken;
            var dashboard = new MainWindow(profile);
            dashboard.Show();
            Close();
        }
        catch (HttpRequestException)
        {
            ShowFeedback("Impossible de joindre Supabase. Vérifiez votre connexion Internet puis réessayez.", isError: true);
        }
        catch (TaskCanceledException)
        {
            ShowFeedback("La demande a expiré. Vérifiez votre connexion Internet puis réessayez.", isError: true);
        }
        finally
        {
            SignInButton.IsEnabled = true;
            SignInButton.Content = "Se connecter";
        }
    }

    private async void ForgotPassword_Click(object sender, RoutedEventArgs e)
    {
        var email = EmailInput.Text.Trim();
        if (!IsValidEmail(email))
        {
            ShowFeedback("Saisissez votre adresse e-mail pour recevoir le lien de réinitialisation.", isError: true);
            EmailInput.Focus();
            return;
        }

        try
        {
            var result = await _authService.RecoverPasswordAsync(email);
            ShowFeedback(result.Message, isError: !result.Succeeded);
        }
        catch (HttpRequestException)
        {
            ShowFeedback("Impossible de joindre Supabase. Vérifiez votre connexion Internet puis réessayez.", isError: true);
        }
    }

    private void ShowFeedback(string message, bool isError)
    {
        FeedbackText.Text = message;
        FeedbackText.Foreground = isError
            ? new SolidColorBrush(Color.FromRgb(180, 35, 24))
            : new SolidColorBrush(Color.FromRgb(49, 92, 135));
        FeedbackText.Visibility = Visibility.Visible;
    }

    private static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        try
        {
            return new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
