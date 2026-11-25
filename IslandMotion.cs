using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Island;

public static class IslandMotion
{
    public static readonly DependencyProperty SpeedProperty = DependencyProperty.RegisterAttached(
        "Speed", typeof(int), typeof(IslandMotion),
        new FrameworkPropertyMetadata(100, FrameworkPropertyMetadataOptions.Inherits, ScaleChanged));

    public static readonly DependencyProperty ScaleProperty = DependencyProperty.RegisterAttached(
        "Scale", typeof(double), typeof(IslandMotion), new PropertyMetadata(1d, ScaleChanged));
    private static readonly DependencyProperty FeedbackTransformProperty = DependencyProperty.RegisterAttached(
        "FeedbackTransform", typeof(ScaleTransform), typeof(IslandMotion));

    public static void SetSpeed(DependencyObject element, int value) => element.SetValue(SpeedProperty, value);
    public static int GetSpeed(DependencyObject element) => (int)element.GetValue(SpeedProperty);
    public static void SetScale(DependencyObject element, double value) => element.SetValue(ScaleProperty, value);
    public static double GetScale(DependencyObject element) => (double)element.GetValue(ScaleProperty);

    internal static TimeSpan Duration(DependencyObject element, double milliseconds)
    {
        int speed = GetSpeed(element);
        return speed > 0 && SystemParameters.ClientAreaAnimation
            ? TimeSpan.FromMilliseconds(milliseconds * 100 / speed) : TimeSpan.Zero;
    }

    internal static void ApplyRenderMode(IntPtr handle, bool software)
    {
        if (handle == IntPtr.Zero || HwndSource.FromHwnd(handle)?.CompositionTarget is not HwndTarget target)
            return;
        var mode = software ? RenderMode.SoftwareOnly : RenderMode.Default;
        if (target.RenderMode != mode)
            target.RenderMode = mode;
    }

    internal static DoubleAnimation Ease(double from, double to, TimeSpan duration, bool bothEnds = false) =>
        new(from, to, duration)
        {
            EasingFunction = bothEnds
                ? new SineEase { EasingMode = EasingMode.EaseInOut }
                : new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    internal static double SmoothStep(double fraction)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        return fraction * fraction * (3 - 2 * fraction);
    }

    private static void ScaleChanged(DependencyObject element, DependencyPropertyChangedEventArgs change)
    {
        if (element is not FrameworkElement control)
            return;
        var duration = Duration(element, GetScale(element) < 1 ? 95 : 165);
        double target = duration > TimeSpan.Zero ? GetScale(element) : 1;
        if (control.GetValue(FeedbackTransformProperty) is not ScaleTransform scale)
        {
            if (target == 1)
                return;
            scale = new ScaleTransform();
            control.RenderTransformOrigin = new Point(.5, .5);
            control.RenderTransform = scale;
            control.SetValue(FeedbackTransformProperty, scale);
        }
        double start = scale.ScaleX;
        scale.ScaleX = scale.ScaleY = target;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, duration > TimeSpan.Zero ? Ease(start, target, duration) : null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, duration > TimeSpan.Zero ? Ease(start, target, duration) : null);
    }
}
