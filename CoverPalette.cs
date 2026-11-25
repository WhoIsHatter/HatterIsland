using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Island;

internal static class CoverPalette
{
    public static (Color Primary, Color Secondary)? GetColors(BitmapSource? artwork)
    {
        if (artwork is null || artwork.PixelWidth == 0 || artwork.PixelHeight == 0)
            return null;

        double scale = Math.Min(1, 24d / Math.Max(artwork.PixelWidth, artwork.PixelHeight));
        byte[] pixels;
        try
        {
            var sample = new FormatConvertedBitmap(new TransformedBitmap(artwork, new ScaleTransform(scale, scale)),
                PixelFormats.Bgra32, null, 0);
            pixels = new byte[sample.PixelWidth * sample.PixelHeight * 4];
            sample.CopyPixels(pixels, sample.PixelWidth * 4, 0);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or COMException)
        {
            return null;
        }
        var hues = new (double Weight, double Red, double Green, double Blue)[12];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 140)
                continue;
            int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            int high = Math.Max(r, Math.Max(g, b));
            int chroma = high - Math.Min(r, Math.Min(g, b));
            if (high < 32 || chroma < 15)
                continue;
            double hue = high == r ? (g - b) / (double)chroma
                : high == g ? 2 + (b - r) / (double)chroma : 4 + (r - g) / (double)chroma;
            int index = ((int)Math.Round(hue * 2) + hues.Length) % hues.Length;
            double weight = chroma * (.35 + high / 255d);
            ref var bucket = ref hues[index];
            bucket.Weight += weight;
            bucket.Red += r * weight;
            bucket.Green += g * weight;
            bucket.Blue += b * weight;
        }

        int main = 0;
        for (int i = 1; i < hues.Length; i++)
            if (hues[i].Weight > hues[main].Weight)
                main = i;
        var best = hues[main];
        if (best.Weight == 0)
            return null;

        int accent = (main + 2) % hues.Length;
        for (int offset = 3; offset <= hues.Length - 2; offset++)
        {
            int candidate = (main + offset) % hues.Length;
            if (hues[candidate].Weight > hues[accent].Weight)
                accent = candidate;
        }
        Color primary = Lift(best.Red, best.Green, best.Blue);
        var second = hues[accent];
        Color secondary = second.Weight >= best.Weight * .14
            ? Lift(second.Red, second.Green, second.Blue)
            : Highlight(primary);
        return (primary, secondary);
    }

    private static Color Lift(double red, double green, double blue)
    {
        double peak = Math.Max(red, Math.Max(green, blue));
        byte Channel(double value) => (byte)(30 + 216 * value / peak);
        return Color.FromRgb(Channel(red), Channel(green), Channel(blue));
    }

    internal static Color Highlight(Color color) => Color.FromRgb(
        (byte)((color.R + 255) / 2), (byte)((color.G + 255) / 2), (byte)((color.B + 255) / 2));
}
