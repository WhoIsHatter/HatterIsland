using System.Windows;
using System.Windows.Media;

namespace Island;

internal static class IslandPalette
{
    public static void Apply(ResourceDictionary resources, IslandSettings settings)
    {
        var fill = settings.CustomPalette ? Parse(settings.SurfaceColor) :
            settings.LightTheme ? Color.FromRgb(244, 241, 236) : Colors.Black;
        var text = settings.CustomPalette ? Parse(settings.TextColor) :
            settings.LightTheme ? Color.FromRgb(30, 27, 28) : Color.FromRgb(244, 244, 247);
        var accent = settings.CustomPalette ? Parse(settings.AccentColor) :
            settings.LightTheme ? Color.FromRgb(94, 57, 151) : Color.FromRgb(197, 174, 246);
        var panel = Mix(fill, text, 0.075);

        resources["IslandFill"] = Brush(fill);
        resources["IslandText"] = Brush(text);
        resources["IslandMuted"] = Brush(Mix(text, fill, .28));
        resources["IslandBorder"] = Brush(Mix(fill, text, .17));
        resources["IslandAccent"] = Brush(accent);
        resources["IslandWave"] = Brush(Parse(settings.WaveColor));
        resources["IslandDanger"] = Brush(settings.LightTheme ? Color.FromRgb(151, 51, 64) : Color.FromRgb(244, 164, 172));
        resources["IslandDivider"] = Brush(Mix(fill, text, .115));
        resources["PanelFill"] = Brush(panel);
        resources["PanelField"] = Brush(Mix(fill, text, .035));
        resources["ControlFill"] = Brush(Mix(fill, text, .11));
        resources["ControlHover"] = Brush(Mix(fill, accent, .21));
        resources["ControlDown"] = Brush(Mix(fill, accent, .31));
        resources["PanelRail"] = Brush(Mix(fill, text, .052));
        resources["PanelContent"] = Brush(Mix(fill, text, .025));
        resources["AccentWash"] = Brush(Mix(fill, accent, .16));
        resources["PanelCorner"] = new CornerRadius(settings.PanelRadius);
        resources["MenuCorner"] = new CornerRadius(settings.MenuRadius);
        resources["MenuIconVisibility"] = settings.MenuIcons ? Visibility.Visible : Visibility.Collapsed;
        double rowPadding = settings.MenuDensity switch { "compact" => 5, "spacious" => 10, _ => 7 };
        resources["MenuRowPadding"] = new Thickness(10, rowPadding, 10, rowPadding);
    }

    public static (Color Accent, Color AccentInk, Color Secondary, Color SecondaryInk) PlayerColors(
        ResourceDictionary resources, Color? track)
    {
        Color Read(string name) => ((SolidColorBrush)resources[name]).Color;
        var rail = Read("IslandBorder");
        Color accent = track ?? Read("IslandAccent");
        Color toward = ContrastingInk(rail);
        for (int step = 1; step <= 5 && Contrast(accent, rail) < 3; step++)
            accent = Mix(accent, toward, .20);
        Color secondary = track is { } tint ? Mix(Read("IslandFill"), tint, .12) : Read("PanelRail");
        Color ink = Read("IslandText");
        if (Contrast(ink, secondary) < 4.5)
            ink = ContrastingInk(secondary);
        return (accent, ContrastingInk(accent), secondary, ink);
    }

    private static Color ContrastingInk(Color color) =>
        Contrast(Colors.Black, color) >= Contrast(Colors.White, color) ? Colors.Black : Colors.White;

    private static double Contrast(Color first, Color second)
    {
        static double Light(Color color) => .2126 * color.ScR + .7152 * color.ScG + .0722 * color.ScB;
        double a = Light(first);
        double b = Light(second);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }

    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * amount),
        (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));

    private static Brush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
