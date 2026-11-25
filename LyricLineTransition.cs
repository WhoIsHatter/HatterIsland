using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Island;

internal sealed class LyricLineTransition(TextBlock label, Action? textChanged = null)
{
    private string requested = "";
    private long version;

    public void Show(string text, bool immediate = false)
    {
        var enter = IslandMotion.Duration(label, 155);
        if (immediate || enter == TimeSpan.Zero)
        {
            if (text != label.Text || text != requested || label.Opacity != 1)
            {
                requested = text;
                version++;
                label.BeginAnimation(UIElement.OpacityProperty, null);
                label.Opacity = 1;
                label.RenderTransform = Transform.Identity;
                SetText(text);
            }
            return;
        }
        if (text == requested)
            return;

        requested = text;
        long update = ++version;
        if (text.Length > 0 && text == label.Text && label.Visibility == Visibility.Visible)
        {
            Enter(text, enter, label.Opacity);
            return;
        }
        if (label.Visibility != Visibility.Visible)
        {
            if (text.Length > 0)
                Enter(text, enter);
            return;
        }

        double floor = text.Length == 0 ? 0 : .16;
        var fade = IslandMotion.Ease(label.Opacity, floor, IslandMotion.Duration(label, text.Length == 0 ? 230 : 70));
        label.Opacity = floor;
        fade.Completed += (_, _) =>
        {
            if (update != version)
                return;
            if (text.Length == 0)
                SetText("");
            else
                Enter(text, enter, floor);
        };
        label.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void Enter(string text, TimeSpan duration, double from = 0)
    {
        SetText(text);
        label.Opacity = 1;
        var offset = new TranslateTransform();
        label.RenderTransform = offset;
        label.BeginAnimation(UIElement.OpacityProperty, IslandMotion.Ease(from, 1, duration));
        offset.BeginAnimation(TranslateTransform.YProperty, IslandMotion.Ease(4, 0, duration));
    }

    private void SetText(string text)
    {
        bool changed = label.Text != text || label.Visibility != (text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        label.Text = text;
        label.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (changed)
            textChanged?.Invoke();
    }
}
