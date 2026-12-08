using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Utilitaire de calcul d'empreinte perceptuelle (hash) pour comparer et rechercher des photos d'articles.

/// </summary>

public static class PhotoHash
{
    public static string Compute(string path)
    {
        using var stream = File.OpenRead(path);
        var source = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var scaled = new TransformedBitmap(source, new ScaleTransform(9d / source.PixelWidth, 8d / source.PixelHeight));
        var grayscale = new FormatConvertedBitmap(scaled, PixelFormats.Gray8, null, 0);
        var pixels = new byte[grayscale.PixelWidth * grayscale.PixelHeight];
        grayscale.CopyPixels(pixels, grayscale.PixelWidth, 0);
        ulong hash = 0;
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
        {
            hash <<= 1;
            if (pixels[y * grayscale.PixelWidth + x] > pixels[y * grayscale.PixelWidth + x + 1]) hash |= 1;
        }
        return hash.ToString("X16", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static BitmapImage LoadPreview(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 480;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
