using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Fenêtre d'affichage en grand format de la photo d'un article.

/// </summary>

public partial class PhotoViewerWindow : Window
{
    private readonly PressingApiClient _api;
    private readonly Guid _itemId;
    private byte[]? _bytes;

    public PhotoViewerWindow(PressingApiClient api, Guid itemId, string caption)
    {
        InitializeComponent();
        _api = api;
        _itemId = itemId;
        CaptionText.Text = caption;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _bytes = await _api.LoadItemPhotoBytesAsync(_itemId);
            using var ms = new MemoryStream(_bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            PhotoImage.Source = bmp;
            SaveCopyButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            CaptionText.Text = ex.Message;
        }
    }

    private void SaveCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_bytes is null) return;
        var dlg = new SaveFileDialog { FileName = $"article-{_itemId:N}.jpg", Filter = "Images|*.jpg;*.png;*.bmp" };
        if (dlg.ShowDialog(this) == true) File.WriteAllBytes(dlg.FileName, _bytes);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
