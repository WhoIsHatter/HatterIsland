using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Island;

public sealed class CharacterLayer : FrameworkElement
{
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(33)
    };
    private readonly long startedAt = Stopwatch.GetTimestamp();
    private FrameworkElement? slot;
    private Rect capsule;
    private Brush ink = Brushes.WhiteSmoke;
    private Brush accent = Brushes.Plum;
    private Pen leg = new(Brushes.WhiteSmoke, 1.8);
    private Pen eyelid = new(Brushes.WhiteSmoke, 1.4);
    private double visibility;
    private double speed;
    private bool enabled;
    private bool animated;
    private bool canBlink;
    private bool canDance;
    private bool playing;
    private bool dragging;

    public CharacterLayer() => timer.Tick += (_, _) => InvalidateVisual();

    internal void SetAppearance(FrameworkElement target, bool enabled, bool animated, IslandSettings settings,
        Brush foreground, Brush surface, Brush accent)
    {
        slot = target;
        this.enabled = enabled;
        canBlink = animated && settings.CharacterBlink;
        canDance = animated && settings.CharacterDance;
        this.animated = canBlink || canDance;
        speed = settings.AnimationSpeed / 100d;
        ink = foreground;
        this.accent = accent;
        leg = RoundedPen(surface, 1.8);
        eyelid = RoundedPen(foreground, 1.4);
        Refresh();
    }

    internal void SetPose(Rect capsule, double visibility, bool playing, bool dragging)
    {
        this.capsule = capsule;
        this.visibility = visibility;
        this.playing = playing;
        this.dragging = dragging;
        Refresh();
    }

    private void Refresh()
    {
        if (enabled && animated && visibility > 0)
            timer.Start();
        else
            timer.Stop();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (!enabled || visibility <= 0 || slot is not { IsVisible: true, ActualWidth: > 0 } ||
            PresentationSource.FromVisual(this) is null)
            return;

        var center = slot.TranslatePoint(new Point(slot.ActualWidth / 2, slot.ActualHeight / 2), this);
        double seconds = Stopwatch.GetElapsedTime(startedAt).TotalSeconds * speed;
        double step = canDance && !dragging ? (seconds + (playing ? 1.1 : 0.2)) % (playing ? 7.8 : 15.2) : 2;
        double dance = step < 1.65 ? Math.Sin(Math.PI * step / 1.65) : 0;
        var screenCenter = PointToScreen(center);
        var eyeCenter = new Point(Math.Round(screenCenter.X), Math.Round(screenCenter.Y));
        double eyeOffset = Math.Max(1, Math.Round(PointToScreen(center + new Vector(4.4, 0)).X - screenCenter.X));
        double blinkPhase = (seconds + 1.2) % 4.7;
        double blink = canBlink && blinkPhase < 0.23 ? 1 - 0.91 * Math.Sin(Math.PI * blinkPhase / 0.23) : 1;

        drawing.PushOpacity(visibility);
        if (dance > 0)
            DrawSteps(drawing, center.X, step, dance);
        for (int side = -1; side <= 1; side += 2)
        {
            var eye = PointFromScreen(new Point(eyeCenter.X + side * eyeOffset, eyeCenter.Y));
            if (dance > 0.42)
                DrawHappyEye(drawing, eye);
            else
                drawing.DrawRoundedRectangle(ink, null, new Rect(eye.X - 1.45, eye.Y - 3.15 * blink, 2.9, 6.3 * blink), 1.4, 1.4);
        }
        drawing.Pop();
    }

    private void DrawSteps(DrawingContext drawing, double x, double step, double energy)
    {
        double length = 14.5 * energy;
        double phase = step * Math.Tau * 1.85;
        for (int side = -1; side <= 1; side += 2)
        {
            double stride = Math.Sin(phase + (side < 0 ? Math.PI : 0));
            var hip = new Point(x + side * 4.5, capsule.Bottom - 1.3);
            var foot = new Point(hip.X + stride * 4 * energy + side * energy, hip.Y + length * (0.83 + 0.17 * stride));
            var line = new StreamGeometry();
            using (var path = line.Open())
            {
                path.BeginFigure(hip, false, false);
                path.QuadraticBezierTo(new Point(hip.X - stride * 2, hip.Y + length * 0.55), foot, true, false);
            }
            drawing.DrawGeometry(null, leg, line);
            drawing.DrawEllipse(accent, null, foot, 2.5 * energy, 1.35 * energy);
        }
    }

    private void DrawHappyEye(DrawingContext drawing, Point eye)
    {
        var curve = new StreamGeometry();
        using (var path = curve.Open())
        {
            path.BeginFigure(new Point(eye.X - 2, eye.Y + 1), false, false);
            path.QuadraticBezierTo(new Point(eye.X, eye.Y - 3), new Point(eye.X + 2, eye.Y + 1), true, false);
        }
        drawing.DrawGeometry(null, eyelid, curve);
    }

    private static Pen RoundedPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
}
