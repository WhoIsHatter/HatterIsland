using System.Windows;
using System.Windows.Media;

namespace Island;

public sealed class TimerRing : FrameworkElement
{
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(TimerRing), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(TimerRing), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(TimerRing), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Accent
    {
        get => (Brush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    public Brush Track
    {
        get => (Brush)GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    internal void ShowProgress(double remaining, bool paused)
    {
        Opacity = paused ? .65 : 1;
        var duration = IslandMotion.Duration(this, 185);
        if ((double)GetAnimationBaseValue(ProgressProperty) == remaining &&
            (duration > TimeSpan.Zero || (double)GetValue(ProgressProperty) == remaining))
            return;
        double previous = (double)GetValue(ProgressProperty);
        SetValue(ProgressProperty, remaining);
        BeginAnimation(ProgressProperty, duration > TimeSpan.Zero
            ? IslandMotion.Ease(previous, remaining, duration) : null);
    }

    protected override void OnRender(DrawingContext context)
    {
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var size = Math.Min(ActualWidth, ActualHeight);
        var thickness = Math.Clamp(size * .053, 1.5, 5);
        var radius = (size - thickness) / 2 - .5;
        if (radius <= 0)
            return;
        context.DrawEllipse(null, new Pen(Track, thickness), center, radius, radius);
        double progress = (double)GetValue(ProgressProperty);
        if (progress <= 0)
            return;
        var pen = new Pen(Accent, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (progress >= .9999)
        {
            context.DrawEllipse(null, pen, center, radius, radius);
            return;
        }
        var theta = 2 * Math.PI * progress;
        var end = new Point(center.X + radius * Math.Sin(theta), center.Y - radius * Math.Cos(theta));
        var arc = new StreamGeometry();
        using (var path = arc.Open())
        {
            path.BeginFigure(new Point(center.X, center.Y - radius), false, false);
            path.ArcTo(end, new Size(radius, radius), 0, progress > .5, SweepDirection.Clockwise, true, false);
        }
        context.DrawGeometry(null, pen, arc);
    }
}
