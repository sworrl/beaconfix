using System.Windows.Media;
using System.Windows.Media.Imaging;
using BeaconFix.Core;

namespace BeaconFix.Desktop;

/// <summary>Decodes RainViewer PNG tiles to RGBA for the nowcast grid, using WPF's image codec.</summary>
public sealed class WpfRadarImageDecoder : IRadarImageDecoder
{
    public RgbaImage? Decode(byte[] encoded)
    {
        try
        {
            using var stream = new MemoryStream(encoded);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();

            var converted = new FormatConvertedBitmap();
            converted.BeginInit();
            converted.Source = image;
            converted.DestinationFormat = PixelFormats.Bgra32;
            converted.EndInit();
            converted.Freeze();

            var width = converted.PixelWidth;
            var height = converted.PixelHeight;
            var stride = width * 4;
            var bgra = new byte[stride * height];
            converted.CopyPixels(bgra, stride, 0);

            // WPF gives BGRA; the nowcast maths wants RGBA.
            for (var i = 0; i < bgra.Length; i += 4)
                (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            return new RgbaImage(width, height, bgra);
        }
        catch
        {
            return null;
        }
    }
}
