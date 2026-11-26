using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Island;

public sealed class WaveLayer : FrameworkElement
{
    private static readonly DependencyProperty ContourRevealProperty = DependencyProperty.Register(
        "ContourReveal", typeof(double), typeof(WaveLayer), new FrameworkPropertyMetadata(0d,
            FrameworkPropertyMetadataOptions.AffectsRender, (element, _) => ((WaveLayer)element).Refresh()));

    private Rect surface;
    private double cornerRadius;
    private double strength;
    private double contourStrength;
    private double contourDetail;
    private double garlandBrightness;
    private int garlandSpacing = 18;
    private double garlandShare;
    private double baseAmplitude;
    private double speed;
    private bool enabled;
    private bool showContour;
    private bool animateContour;
    private bool reducedMotion;
    private double contourIntensity;
    private double bass;
    private double quiet;
    private double impact;
    private bool twoTone;
    private bool breath;
    private long sparkStarted;
    private long sweepStarted;
    private double sparkStrength;
    private (double Remaining, double Rate, long SampledAt)? trackEnd;
    private ScaleTransform? skinScale;
    private TimeSpan? lastFrame;
    private bool rendering;
    private Brush fill = Brushes.Black;
    private Color fallbackColor = Colors.PaleVioletRed;
    private (Color Primary, Color Secondary)? tintTarget;
    private readonly SolidColorBrush contourBrush = new(Colors.PaleVioletRed);
    private readonly SolidColorBrush accentBrush = new(Colors.LightPink);
    private readonly SolidColorBrush sweepBrush = new(Colors.PaleVioletRed);
    private Pen outline = new(Brushes.PaleVioletRed, 0.95);
    private readonly Pen contourOutline;
    private readonly Pen contourAccent;
    private readonly Pen sparkPen;
    private readonly Pen sweepPen;
    private double ContourReveal => (double)GetValue(ContourRevealProperty);
    private bool DrawingContour => showContour || ContourReveal > 0;
    internal event Action<double>? GarlandShareChanged;

    public WaveLayer()
    {
        contourOutline = new Pen(contourBrush, 1.55) { LineJoin = PenLineJoin.Round };
        contourAccent = new Pen(accentBrush, 1.4)
        {
            LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
        };
        sparkPen = MovingPen(accentBrush, 2.25);
        sweepPen = MovingPen(sweepBrush, 1.9);
    }

    private static Pen MovingPen(Brush brush, double width) => new(brush, width)
    {
        LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
    };

    internal void Configure(bool enabled, int speedPercent, int heightPercent, Brush surfaceBrush, Brush waveBrush,
        (Color Primary, Color Secondary)? colors)
    {
        this.enabled = enabled;
        speed = speedPercent / 100d;
        baseAmplitude = Math.Clamp(heightPercent * .132, 3, 18);
        if (surfaceBrush is LinearGradientBrush gradient)
        {
            var aligned = gradient.Clone();
            aligned.MappingMode = BrushMappingMode.Absolute;
            fill = aligned;
        }
        else
            fill = surfaceBrush;
        outline = new Pen(waveBrush, 0.95);
        if (waveBrush is SolidColorBrush solid)
            fallbackColor = solid.Color;
        SetContourColors(colors, TimeSpan.Zero);
        Refresh();
        InvalidateVisual();
    }

    internal void SetMusicContour(bool show, bool animate, double intensity, ScaleTransform scale, TimeSpan fade)
    {
        bool revealChanged = showContour != show;
        if (!revealChanged && animateContour == animate && contourIntensity == intensity && skinScale == scale &&
            (fade > TimeSpan.Zero || ContourReveal == (show ? 1 : 0)))
            return;
        showContour = show;
        animateContour = animate;
        if (!show || !animate)
            sparkStarted = sweepStarted = 0;
        contourIntensity = intensity;
        skinScale = scale;
        contourBrush.Opacity = .28 + intensity * .72;
        accentBrush.Opacity = contourBrush.Opacity * .83;
        if (revealChanged || fade == TimeSpan.Zero)
        {
            double from = ContourReveal;
            double target = show ? 1 : 0;
            SetValue(ContourRevealProperty, target);
            BeginAnimation(ContourRevealProperty, fade > TimeSpan.Zero && from != target
                ? IslandMotion.Ease(from, target, fade, bothEnds: true)
                : null);
        }
        Refresh();
        InvalidateVisual();
    }

    internal void SetGarland(double brightness, int spacing)
    {
        if (garlandBrightness == brightness && garlandSpacing == spacing)
            return;
        garlandBrightness = brightness;
        garlandSpacing = spacing;
        Refresh();
        InvalidateVisual();
    }

    internal void SetContourColors((Color Primary, Color Secondary)? colors, TimeSpan transition)
    {
        var target = colors ?? (fallbackColor, CoverPalette.Highlight(fallbackColor));
        if (tintTarget == target)
            return;
        tintTarget = target;
        var duration = DrawingContour ? transition : TimeSpan.Zero;
        AnimateTint(contourBrush, target.Item1, duration);
        AnimateTint(accentBrush, target.Item2, duration);
    }

    private static void AnimateTint(SolidColorBrush brush, Color target, TimeSpan duration)
    {
        Color from = brush.Color;
        brush.Color = target;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, duration > TimeSpan.Zero
            ? new ColorAnimation(from, target, duration) { FillBehavior = FillBehavior.Stop }
            : null);
    }

    internal void SetContourStyle(bool useTwoTones, bool breathe)
    {
        if (twoTone == useTwoTones && breath == breathe)
            return;
        twoTone = useTwoTones;
        breath = breathe;
        InvalidateVisual();
    }

    internal void SetReducedMotion(bool reduced)
    {
        if (reducedMotion == reduced)
            return;
        reducedMotion = reduced;
        lastFrame = null;
        if (reduced)
            sparkStarted = sweepStarted = 0;
        InvalidateVisual();
    }

    internal void SetMusicPulse(double bassLevel, double quietLevel, double rhythmImpact)
    {
        if (!showContour)
            return;
        bass = bassLevel;
        quiet = quietLevel;
        impact = rhythmImpact;
        if (animateContour && !reducedMotion)
            InvalidateVisual();
    }

    internal void StartSpark(double strength)
    {
        if (!showContour || !animateContour || reducedMotion)
            return;
        sparkStarted = Stopwatch.GetTimestamp();
        sparkStrength = strength;
    }

    internal void StartCoverSweep()
    {
        if (!showContour || !animateContour || reducedMotion)
            return;
        sweepBrush.Color = tintTarget?.Primary ?? fallbackColor;
        sweepStarted = Stopwatch.GetTimestamp();
    }

    internal void SetTrackFinale(double? remaining, double rate)
    {
        if (remaining is { } seconds)
            trackEnd = (Math.Max(0, seconds), rate, Stopwatch.GetTimestamp());
        else if (showContour || ContourReveal == 0)
            trackEnd = null;
    }

    internal static (double Calm, double Retreat) FinaleProgress(double seconds) =>
        (1 - IslandMotion.SmoothStep(seconds / 4.5), 1 - IslandMotion.SmoothStep(seconds / .85));

    internal void SetSurface(Rect bounds, double radius, double waveStrength, double musicStrength, double openness)
    {
        if (surface == bounds && cornerRadius == radius && strength == waveStrength && contourStrength == musicStrength &&
            contourDetail == openness)
            return;
        surface = bounds;
        cornerRadius = radius;
        strength = waveStrength;
        contourStrength = musicStrength;
        contourDetail = openness;
        Refresh();
        if (DrawingContour || rendering)
            InvalidateVisual();
    }

    private void Refresh()
    {
        double share = garlandBrightness > 0 ? Math.Clamp(ContourReveal * contourStrength, 0, 1) : 0;
        if (share != garlandShare)
        {
            garlandShare = share;
            GarlandShareChanged?.Invoke(share);
        }

        bool active = DrawingContour ? animateContour && contourStrength > 0 : enabled && strength > 0;
        if (active == rendering)
            return;

        rendering = active;
        lastFrame = null;
        if (active)
            CompositionTarget.Rendering += DrawFrame;
        else
            CompositionTarget.Rendering -= DrawFrame;
        InvalidateVisual();
    }

    private void DrawFrame(object? sender, EventArgs e)
    {
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
        if (DrawingContour && lastFrame is { } last &&
            now - last < TimeSpan.FromMilliseconds(reducedMotion ? 32 : 13))
            return;
        lastFrame = now;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (DrawingContour)
        {
            double amount = ContourReveal * contourStrength;
            if (amount > 0 && surface.Width > 4 && surface.Height > 4)
                DrawContour(drawing, amount);
            return;
        }

        if (!enabled || strength <= 0)
            return;
        DrawLegacyWave(drawing);
    }

    private void DrawLegacyWave(DrawingContext drawing)
    {
        double left = surface.Left + cornerRadius;
        double right = surface.Right - cornerRadius;
        double width = right - left;
        if (width <= 4)
            return;

        double y = surface.Bottom - 0.65;
        double phase = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency * speed;
        double amplitude = strength * baseAmplitude;
        int steps = (int)Math.Ceiling(width / 1.8);
        var shape = new StreamGeometry();
        using (var edge = shape.Open())
        {
            edge.BeginFigure(new Point(left, y), isFilled: true, isClosed: false);
            for (int i = 1; i < steps; i++)
            {
                double t = (double)i / steps;
                double along = width * t;
                double envelope = Math.Pow(Math.Sin(Math.PI * t), 0.78);
                double lobes = 0.5 + 0.5 * Math.Cos(along * Math.Tau / 24 + 0.14 * Math.Sin(phase * 4 + along * 0.07));
                double pulse = 0.66 + 0.34 * Math.Sin(along * 0.055 - phase * 7);
                double depth = envelope * amplitude * (0.12 + Math.Pow(lobes, 1.8) * pulse);
                edge.LineTo(new Point(left + along, y + depth), true, true);
            }
            edge.LineTo(new Point(right, y), true, true);
            edge.LineTo(new Point(right, y - 2), false, false);
            edge.LineTo(new Point(left, y - 2), false, false);
        }
        DrawSurface(drawing, shape, surface.Left, surface.Right, outline);
    }

    private void DrawContour(DrawingContext drawing, double amount)
    {
        double scaleX = skinScale?.ScaleX ?? 1;
        double scaleY = skinScale?.ScaleY ?? 1;
        double widen = surface.Width * (scaleX - 1) / 2;
        double stretch = surface.Height * (scaleY - 1);
        const double gap = .65;
        double left = surface.Left - widen - gap;
        double top = surface.Top - stretch * .38 - gap;
        double right = surface.Right + widen + gap;
        double bottom = surface.Bottom + stretch * .62 + gap;
        double rx = Math.Min((right - left) / 2, cornerRadius * scaleX + gap);
        double ry = Math.Min((bottom - top) / 2, cornerRadius * scaleY + gap);
        double horizontal = Math.Max(0, right - left - 2 * rx);
        double vertical = Math.Max(0, bottom - top - 2 * ry);
        double quarter = Math.PI * (rx + ry) / 4;
        double perimeter = 2 * (horizontal + vertical) + 4 * quarter;
        double lobes = Math.Max(4, Math.Round(perimeter / 27));
        long now = Stopwatch.GetTimestamp();
        double phase = animateContour ? now / (double)Stopwatch.Frequency * speed : 0;
        bool fullEffects = animateContour && !reducedMotion;
        var finale = fullEffects && trackEnd is { } end
            ? FinaleProgress(end.Remaining - Stopwatch.GetElapsedTime(end.SampledAt, now).TotalSeconds * end.Rate)
            : (Calm: 0d, Retreat: 0d);
        if (finale.Retreat >= 1)
            return;
        double spark = SweepProgress(sparkStarted, now, .64);
        double sweep = SweepProgress(sweepStarted, now, .88);
        if (finale.Retreat > 0)
            spark = sweep = 1;
        double breathDepth = breath && fullEffects ? 1 - quiet * .86 + impact * .40 : 1;
        double responsiveDepth = fullEffects ? (.40 + bass * .76) * breathDepth : .40;
        double depth = .40 + (responsiveDepth - .40) * contourDetail;
        double amplitude = amount * Math.Min(21 - stretch * .62,
            baseAmplitude * depth * (1 - finale.Calm * .92));
        double pointSpacing = reducedMotion ? 2.8 : 1.8;
        double distance = 0;
        var shape = new StreamGeometry();
        var highlights = twoTone ? new StreamGeometry() : null;
        var ending = finale.Retreat > 0 ? new StreamGeometry() : null;
        var sparkPath = spark < 1 ? new StreamGeometry() : null;
        var sweepPath = sweep < 1 ? new StreamGeometry() : null;
        int bulbCount = garlandBrightness > 0
            ? Math.Clamp((int)Math.Round(2 * (surface.Width + surface.Height) / garlandSpacing), 6, 96) : 0;
        var bulbs = bulbCount > 0 ? new List<(int Index, Point Hook, Point Lamp, double Stagger)>(bulbCount) : null;
        int nextBulb = 0;
        double previousTravel = 0;
        Point previousVertex = default;
        Vector previousNormal = default;
        using (var accent = highlights?.Open())
        using (var endingPath = ending?.Open())
        using (var sparkTrace = sparkPath?.Open())
        using (var sweepTrace = sweepPath?.Open())
        using (var path = shape.Open())
        {
            bool highlighting = false, showingEnding = false, showingSpark = false, showingSweep = false;
            void Plot(Point point, Vector normal, double traveled, bool first = false)
            {
                double angle = traveled * Math.Tau / perimeter;
                double shapePhase = .42 * Math.Sin(phase * 3 + angle * 3) + .20 * Math.Sin(angle * 2 - phase);
                double crest = .5 + .5 * Math.Cos(angle * lobes + shapePhase);
                double motion = .58 + .27 * Math.Sin(angle * 3 - phase * 4.7) + .15 * Math.Sin(angle * 7 + phase * 2.3);
                double edgeStrength = .32 + .68 * Math.Max(0, normal.Y) + .12 * Math.Max(0, -normal.Y);
                double crestHeight = crest * crest * motion;
                Point vertex = point + normal * (amplitude * edgeStrength * (.05 + crestHeight));
                if (first)
                    path.BeginFigure(vertex, isFilled: true, isClosed: true);
                else
                    path.LineTo(vertex, true, true);
                double fraction = traveled / perimeter;
                const double nearCover = .965;
                bool visible = endingPath is null || CircleDistance(fraction, nearCover) < (1 - finale.Retreat) * .5;
                if (bulbs is not null)
                {
                    for (; nextBulb < bulbCount; nextBulb++)
                    {
                        double stagger = Math.Sin(nextBulb * 2.399) * .10;
                        double bulbFraction = (nextBulb + .5) / bulbCount;
                        double bulbTravel = bulbFraction * perimeter;
                        if (bulbTravel > traveled)
                            break;
                        if (endingPath is not null && CircleDistance(bulbFraction, nearCover) >= (1 - finale.Retreat) * .5)
                            continue;
                        double mix = (bulbTravel - previousTravel) / Math.Max(.001, traveled - previousTravel);
                        var hook = previousVertex + (vertex - previousVertex) * mix;
                        var outward = previousNormal + (normal - previousNormal) * mix;
                        var lamp = hook + outward * (2.35 + stagger) + new Vector(stagger, .85);
                        bulbs.Add((nextBulb, hook, lamp, stagger));
                    }
                    previousVertex = vertex;
                    previousNormal = normal;
                    previousTravel = traveled;
                }
                Trace(accent, vertex, visible && crestHeight > .50, ref highlighting);
                Trace(endingPath, vertex, visible, ref showingEnding);
                if (sparkTrace is not null)
                    Trace(sparkTrace, vertex, CircleDistance(fraction, nearCover + spark) < .048, ref showingSpark);
                if (sweepTrace is not null)
                    Trace(sweepTrace, vertex, CircleDistance(fraction, nearCover + sweep) < .12, ref showingSweep);
            }

            void Side(Point start, Vector direction, Vector normal, double length)
            {
                int steps = (int)Math.Ceiling(length / pointSpacing);
                for (int i = 1; i <= steps; i++)
                {
                    double along = length * i / steps;
                    Plot(start + direction * along, normal, distance + along);
                }
                distance += length;
            }

            void Corner(double cx, double cy, double startAngle)
            {
                int steps = (int)Math.Ceiling(quarter / pointSpacing);
                for (int i = 1; i <= steps; i++)
                {
                    double fraction = (double)i / steps;
                    double angle = startAngle + Math.PI / 2 * fraction;
                    double cos = Math.Cos(angle), sin = Math.Sin(angle);
                    var normal = new Vector(cos / rx, sin / ry);
                    normal.Normalize();
                    Plot(new Point(cx + rx * cos, cy + ry * sin), normal, distance + quarter * fraction);
                }
                distance += quarter;
            }

            var start = new Point(left + rx, top);
            Plot(start, new Vector(0, -1), 0, first: true);
            Side(start, new Vector(1, 0), new Vector(0, -1), horizontal);
            Corner(right - rx, top + ry, -Math.PI / 2);
            Side(new Point(right, top + ry), new Vector(0, 1), new Vector(1, 0), vertical);
            Corner(right - rx, bottom - ry, 0);
            Side(new Point(right - rx, bottom), new Vector(-1, 0), new Vector(0, 1), horizontal);
            Corner(left + rx, bottom - ry, Math.PI / 2);
            Side(new Point(left, bottom - ry), new Vector(0, -1), new Vector(-1, 0), vertical);
            Corner(left + rx, top + ry, Math.PI);
        }
        double light = breath && fullEffects ? 1 - quiet * .76 : 1;
        drawing.PushOpacity(amount * light * (1 - finale.Calm * .54) * (1 - finale.Retreat));
        DrawSurface(drawing, shape, left + gap, right - gap, ending is null ? contourOutline : null);
        if (ending is not null)
            drawing.DrawGeometry(null, contourOutline, ending);
        if (highlights is not null)
            drawing.DrawGeometry(null, contourAccent, highlights);
        if (breath && fullEffects && impact > .01)
        {
            drawing.PushOpacity(impact * .52);
            drawing.DrawGeometry(null, contourOutline, ending ?? shape);
            drawing.Pop();
        }
        drawing.Pop();
        DrawSweep(drawing, sweepPath, sweepPen, amount * Math.Sin(sweep * Math.PI));
        DrawSweep(drawing, sparkPath, sparkPen, amount * sparkStrength * Math.Sin(spark * Math.PI));
        if (bulbs is { Count: > 0 })
        {
            drawing.PushOpacity(amount * garlandBrightness * (1 - finale.Retreat));
            foreach (var bulb in bulbs)
                SeasonDecoration.DrawGarlandBulb(drawing, bulb.Index, bulb.Hook, bulb.Lamp, bulb.Stagger);
            drawing.Pop();
        }
    }

    private void DrawSurface(DrawingContext drawing, Geometry shape, double left, double right, Pen? stroke)
    {
        if (fill is LinearGradientBrush gradient)
        {
            if (gradient.StartPoint.X != left)
                gradient.StartPoint = new Point(left, 0);
            if (gradient.EndPoint.X != right)
                gradient.EndPoint = new Point(right, 0);
        }
        drawing.DrawGeometry(fill, stroke, shape);
    }

    private static double SweepProgress(long started, long now, double duration) =>
        started == 0 ? 1 : Math.Clamp(Stopwatch.GetElapsedTime(started, now).TotalSeconds / duration, 0, 1);

    private static double CircleDistance(double a, double b)
    {
        double distance = Math.Abs(a - b) % 1;
        return Math.Min(distance, 1 - distance);
    }

    private static void Trace(StreamGeometryContext? path, Point point, bool visible, ref bool started)
    {
        if (path is null)
            return;
        if (visible && started)
            path.LineTo(point, true, true);
        else if (visible)
            path.BeginFigure(point, isFilled: false, isClosed: false);
        started = visible;
    }

    private static void DrawSweep(DrawingContext drawing, StreamGeometry? path, Pen pen, double opacity)
    {
        if (path is null || opacity <= 0)
            return;
        drawing.PushOpacity(opacity);
        drawing.DrawGeometry(null, pen, path);
        drawing.Pop();
    }
}
