using System.Windows;
using Microsoft.Win32;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre de recherche d'articles par similarité de photo.

/// </summary>

public partial class PhotoSearchWindow : Window
{
    private readonly PressingApiClient _api;
    private string? _photoHash;
    public PhotoSearchWindow(PressingApiClient api)
    {
        InitializeComponent();
        _api = api;
    }
    private void ChoosePhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choisir une photo de vêtement", Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _photoHash = PhotoHash.Compute(dialog.FileName);
            PreviewImage.Source = PhotoHash.LoadPreview(dialog.FileName);
            PhotoFileText.Text = System.IO.Path.GetFileName(dialog.FileName);
            SearchButton.IsEnabled = true;
            StatusText.Text = "Photo analysée. Clique sur Rechercher le vêtement.";
            ResultsGrid.ItemsSource = null;
        }
        catch (Exception ex) { _photoHash = null; SearchButton.IsEnabled = false; MessageBox.Show(this, ex.Message, "Photo illisible", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_photoHash is null) return;
        SearchButton.IsEnabled = false;
        StatusText.Text = "Recherche des articles ressemblants…";
        try
        {
            var results = await _api.SearchByPhotoAsync(_photoHash);
            ResultsGrid.ItemsSource = results;
            StatusText.Text = results.Count == 0 ? "Aucun article assez ressemblant. Essaie une photo plus nette ou prise sous un autre angle." : results.Count + " article(s) trouvé(s), triés par ressemblance.";
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally { SearchButton.IsEnabled = true; }
    }
}
