using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Island;

internal sealed class KaraokeHighlight(TextBlock label, Func<Color?>? trackColor = null)
{
    private ToolLookups.SongLine? displayed;
    private Run[] runs = [];
    private int[] states = [];
    private Brush? muted, accent, ink, fill, sung, highlight;
    private Color? previousTrackColor;

    public (Run Run, ToolLookups.SongWord Word)? ActiveWord { get; private set; }

    public void Update(ToolLookups.SongLine? candidate, TimeSpan position)
    {
        ActiveWord = null;
        if (candidate?.Words is { Count: > 0 } words && candidate.Text == label.Text &&
            (displayed != candidate || runs.Length == 0 || !ReferenceEquals(label.Inlines.FirstInline, runs[0])))
        {
            displayed = candidate;
            runs = words.Select(word => new Run(word.Text)).ToArray();
            states = new int[runs.Length];
            Array.Fill(states, -1);
            label.Inlines.Clear();
            foreach (var run in runs)
                label.Inlines.Add(run);
        }
        if (displayed?.Words is not { } shown || runs.Length == 0 ||
            !ReferenceEquals(label.Inlines.FirstInline, runs[0]))
            return;

        var newMuted = label.TryFindResource("IslandMuted") as Brush ?? Brushes.Gray;
        var newAccent = label.TryFindResource("IslandAccent") as Brush ?? Brushes.Plum;
        var newInk = label.TryFindResource("IslandText") as Brush ?? Brushes.White;
        var newFill = label.TryFindResource("IslandFill") as Brush ?? Brushes.Black;
        Color? nextTrackColor = trackColor?.Invoke();
        if (newMuted != muted || newAccent != accent || newInk != ink || newFill != fill ||
            nextTrackColor != previousTrackColor)
        {
            muted = newMuted;
            accent = newAccent;
            ink = newInk;
            fill = newFill;
            previousTrackColor = nextTrackColor;
            if (accent is SolidColorBrush tint && ink is SolidColorBrush foreground && fill is SolidColorBrush background)
            {
                Color finished = ReadableTint(nextTrackColor ?? tint.Color, foreground.Color, background.Color);
                sung = FrozenBrush(finished);
                highlight = FrozenBrush(Mix(finished, foreground.Color, .75));
            }
            else
            {
                sung = accent;
                highlight = ink;
            }
            Array.Fill(states, -1);
        }

        for (int index = 0; index < shown.Count; index++)
        {
            var word = shown[index];
            int state = position < word.Start ? 0 : position < word.End ? 1 : 2;
            if (state == 1 && displayed == candidate && !string.IsNullOrWhiteSpace(word.Text))
                ActiveWord = (runs[index], word);
            if (states[index] == state)
                continue;
            states[index] = state;
            runs[index].Foreground = state switch { 1 => highlight, 2 => sung, _ => muted };
        }
    }

    private static Color ReadableTint(Color tint, Color foreground, Color background)
    {
        double backdrop = Luminance(background);
        for (double amount = .25; amount < 1; amount += .10)
        {
            var candidate = Mix(tint, foreground, amount);
            double light = Luminance(candidate);
            if ((Math.Max(light, backdrop) + .05) / (Math.Min(light, backdrop) + .05) >= 4.5)
                return candidate;
        }
        return foreground;
    }

    private static double Luminance(Color color) => .2126 * color.ScR + .7152 * color.ScG + .0722 * color.ScB;

    private static Color Mix(Color from, Color to, double amount) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * amount),
        (byte)Math.Round(from.G + (to.G - from.G) * amount),
        (byte)Math.Round(from.B + (to.B - from.B) * amount));

    private static Brush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
