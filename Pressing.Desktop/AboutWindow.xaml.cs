using System.Reflection;
using System.Windows;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class AboutWindow : Window
{
    public AboutWindow(PressingDataService.SettingsRow settings)
    {
        InitializeComponent();
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"Version {version?.Major ?? 1}.{version?.Minor ?? 0}";
        BusinessNameText.Text = settings.BusinessName;
        AddressText.Text = string.IsNullOrWhiteSpace(settings.BusinessAddress) ? "Adresse non renseignée" : settings.BusinessAddress;
        PhoneText.Text = string.IsNullOrWhiteSpace(settings.BusinessPhone) ? "Téléphone non renseigné" : settings.BusinessPhone;
        EmailText.Text = string.IsNullOrWhiteSpace(settings.BusinessEmail) ? "E-mail non renseigné" : settings.BusinessEmail;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
