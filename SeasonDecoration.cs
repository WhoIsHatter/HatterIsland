using System.Windows;
using System.Windows.Media;

namespace Island;

internal sealed class SeasonDecoration : FrameworkElement
{
    private sealed record Palette(Pen Stroke, Brush Secondary, LinearGradientBrush Wash, Geometry Emblem,
        (Color Primary, Color Secondary) MusicColors);

    private sealed class EdgeEmblem(double scale)
    {
        public double Scale { get; } = scale;
        public double Position { get; private set; } = Random.Shared.NextDouble();
        private double duration = 4.5 + Random.Shared.NextDouble() * 2.5;
        private double elapsed;

        public double Opacity => Math.Clamp(Math.Min(elapsed, duration - elapsed) / .65, 0, 1);

        public void Advance(double seconds)
        {
            elapsed += seconds;
            if (elapsed < duration)
                return;
            elapsed -= duration;
            Position = (Position + .22 + Random.Shared.NextDouble() * .56) % 1;
            duration = 4.5 + Random.Shared.NextDouble() * 2.5;
        }
    }

    private static readonly Dictionary<string, Palette> Styles = new()
    {
        ["summer"] = Create(0xFFC363, 0x56D9CE,
            "M 8,4 A 4,4 0 0 1 8,12 A 4,4 0 0 1 8,4 Z M 8,0 L 8,2 M 8,14 L 8,16 M 0,8 L 2,8 M 14,8 L 16,8 M 2.3,2.3 L 3.8,3.8 M 12.2,12.2 L 13.7,13.7 M 2.3,13.7 L 3.8,12.2 M 12.2,3.8 L 13.7,2.3"),
        ["autumn"] = Create(0xF4A05B, 0xD25D49,
            "M 2,13 Q 0,4 14,2 Q 15,13 5,14 M 1,16 Q 5,10 11,6 M 6,11 L 6,7"),
        ["winter"] = Create(0xB9E5FF, 0x719EEB,
            "M 8,0 L 8,16 M 1,4 L 15,12 M 1,12 L 15,4 M 5.5,2 L 8,4.2 L 10.5,2 M 5.5,14 L 8,11.8 L 10.5,14 M 1.4,7 L 4.4,6 L 4.1,3 M 14.6,9 L 11.6,10 L 11.9,13 M 1.4,9 L 4.4,10 L 4.1,13 M 14.6,7 L 11.6,6 L 11.9,3"),
        ["spring"] = Create(0xF5AEC9, 0x83D5A0,
            "M 8,5 Q 4,-1 2,3 Q 1,6 5,8 Q -1,10 2,13 Q 5,16 8,11 Q 11,16 14,13 Q 17,10 11,8 Q 15,6 14,3 Q 12,-1 8,5 Z M 8,7 L 8,9")
    };

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(SeasonDecoration),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private Palette? palette;
    private MotionFrameClock? clock;
    private bool subscribed;
    private bool particlesVisible = true;
    private double speed;
    private TimeSpan? lastFrame;
    private double particleTime;
    private int density;
    private double particleSize = 1;
    private double particleOpacity;
    private bool reactToBass;
    private double bassBurst;
    private readonly EdgeEmblem topEmblem = new(.40);
    private readonly EdgeEmblem bottomEmblem = new(.47);
    private (Size Size, double Radius, RectangleGeometry Geometry)? cachedClip;
    private (Size Size, double Radius, double BottomInset, int Spacing, DrawingGroup Art)? cachedGarland;
    private int garlandSpacing;
    private double garlandBrightness;
    private double garlandContourShare;

    private static readonly Pen GarlandCord = CreateGarlandCord();
    private static readonly (Brush Core, Brush Halo)[] GarlandLights =
    [
        CreateGarlandLight(255, 222, 148),
        CreateGarlandLight(145, 221, 255),
        CreateGarlandLight(255, 160, 177),
        CreateGarlandLight(157, 239, 207)
    ];

    internal (Color Primary, Color Secondary)? MusicColors => palette?.MusicColors;
    internal double GarlandBottomInset { get; set; }
    internal bool DrawGarlandOnSurface { get; set; } = true;

    internal sealed class EdgeGarland : FrameworkElement
    {
        internal const double Bleed = 8;
        private double brightness, corner, bottomInset;
        private int spacing;
        private (Size Size, RectangleGeometry Wire, Bulb[] Bulbs)? cached;
        private readonly record struct Bulb(Point Hook, Vector Outside, double Stagger);
        private MotionFrameClock? clock;
        private double motionSpeed, phase;
        private bool animating;
        private TimeSpan? lastFrame;

        public EdgeGarland() => IsVisibleChanged += (_, _) => RefreshMotion();

        internal void Apply(SeasonProfile profile, bool winter, double radius, double inset)
        {
            brightness = winter && profile.GarlandEnabled ? profile.GarlandBrightness / 100d : 0;
            spacing = profile.GarlandSpacing;
            corner = radius;
            bottomInset = inset;
            cached = null;
            RefreshMotion();
            InvalidateVisual();
        }

        internal void SetFormation(double value)
        {
            Opacity = Math.Clamp((value - .65) / .35, 0, 1);
            RefreshMotion();
        }

        internal void SetMotion(MotionFrameClock frames, int speed)
        {
            clock = frames;
            motionSpeed = speed / 100d;
            RefreshMotion();
        }

        private void RefreshMotion()
        {
            bool active = IsVisible && Opacity > 0 && brightness > 0 && motionSpeed > 0;
            if (active == animating || clock is null)
                return;
            animating = active;
            if (active)
                clock.Subscribe(Advance);
            else
            {
                clock.Unsubscribe(Advance);
                lastFrame = null;
                phase = 0;
                InvalidateVisual();
            }
        }

        private void Advance(TimeSpan now)
        {
            double elapsed = lastFrame is { } previous ? (now - previous).TotalSeconds : .034;
            if (elapsed < .033)
                return;
            lastFrame = now;
            phase += Math.Min(.10, elapsed) * motionSpeed;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing)
        {
            if (brightness == 0 || RenderSize.Width <= 2 * Bleed || RenderSize.Height <= 2 * Bleed + bottomInset)
                return;
            if (cached is not { } current || current.Size != RenderSize)
            {
                var edge = new Rect(Bleed, Bleed, RenderSize.Width - 2 * Bleed, RenderSize.Height - 2 * Bleed - bottomInset);
                double radius = Math.Clamp(corner, 0, Math.Min(edge.Width, edge.Height) / 2);
                var wire = new RectangleGeometry(edge, radius, radius);
                wire.Freeze();
                var path = PathGeometry.CreateFromGeometry(wire);
                var center = new Point(edge.Left + edge.Width / 2, edge.Top + edge.Height / 2);
                int count = Math.Clamp((int)Math.Round((2 * (edge.Width + edge.Height - 4 * radius) + Math.Tau * radius) / spacing), 6, 96);
                var bulbs = new Bulb[count];
                for (int index = 0; index < count; index++)
                {
                    double stagger = Math.Sin(index * 2.399) * .10;
                    path.GetPointAtFractionLength((index + .5) / count, out var hook, out var tangent);
                    var outward = new Vector(tangent.Y, -tangent.X);
                    if (Vector.Multiply(outward, hook - center) < 0)
                        outward = -outward;
                    bulbs[index] = new Bulb(hook, outward, stagger);
                }
                current = (RenderSize, wire, bulbs);
                cached = current;
            }
            drawing.PushOpacity(brightness);
            drawing.DrawGeometry(null, GarlandCord, current.Wire);
            for (int index = 0; index < current.Bulbs.Length; index++)
            {
                var bulb = current.Bulbs[index];
                double swing = animating ? Math.Sin(phase * 3.05 - index * .57) * 1.8 : 0;
                var tangent = new Vector(-bulb.Outside.Y, bulb.Outside.X);
                var lamp = bulb.Hook + bulb.Outside * (2.8 + bulb.Stagger) + tangent * swing;
                DrawGarlandBulb(drawing, index, bulb.Hook, lamp, bulb.Stagger + swing * .16);
            }
            drawing.Pop();
        }
    }

    internal void SetGarlandContourShare(double share)
    {
        if (garlandContourShare == share)
            return;
        garlandContourShare = share;
        if (garlandBrightness > 0)
            InvalidateVisual();
    }

    public SeasonDecoration()
    {
        Visibility = Visibility.Collapsed;
        IsVisibleChanged += (_, _) => RefreshParticles();
    }

    public double Radius
    {
        get => (double)GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    public void Apply(IslandSettings settings, MotionFrameClock frames, bool reducedMotion)
    {
        var profile = settings.ActiveSeasonProfile;
        palette = Styles.GetValueOrDefault(settings.SeasonalStyle);
        if (palette is { } presets &&
            (profile.PrimaryColor.Length > 0 || profile.SecondaryColor.Length > 0 || profile.FillIntensity != 100))
        {
            Color primary = ReadColor(profile.PrimaryColor, presets.MusicColors.Primary);
            Color secondary = ReadColor(profile.SecondaryColor, presets.MusicColors.Secondary);
            palette = Create(primary, secondary, presets.Emblem, profile.FillIntensity);
        }
        garlandSpacing = profile.GarlandSpacing;
        garlandBrightness = settings.SeasonalStyle == "winter" && profile.GarlandEnabled
            ? profile.GarlandBrightness / 100d : 0;
        clock = frames;
        density = profile.SeasonParticleDensity;
        particleSize = profile.SeasonParticleSize / 100d;
        particleOpacity = profile.SeasonParticleOpacity / 100d;
        reactToBass = profile.SeasonParticleBass;
        if (!reactToBass)
            bassBurst = 0;
        SetMotion(settings, reducedMotion);
        Visibility = palette is null ? Visibility.Collapsed : Visibility.Visible;
        InvalidateVisual();
    }

    public void SetMotion(IslandSettings settings, bool reducedMotion)
    {
        speed = settings.Animate && !reducedMotion ?
            settings.AnimationSpeed * settings.ActiveSeasonProfile.SeasonParticleSpeed / 10000d : 0;
        RefreshParticles();
    }

    public Brush TintBackground(Brush background)
    {
        if (palette is not { } seasonal)
            return background;

        if (background is SolidColorBrush { IsFrozen: true } solid)
        {
            var gradient = seasonal.Wash.Clone();
            foreach (var stop in gradient.GradientStops)
            {
                Color tint = stop.Color;
                double amount = tint.A / 255d;
                byte Blend(byte from, byte to) => (byte)Math.Round(from + (to - from) * amount);
                stop.Color = Color.FromRgb(Blend(solid.Color.R, tint.R), Blend(solid.Color.G, tint.G),
                    Blend(solid.Color.B, tint.B));
            }
            gradient.Freeze();
            return gradient;
        }

        // Preserve the live glass and karaoke brushes under one rounded background.
        var bounds = new RectangleGeometry(new Rect(0, 0, 1, 1));
        bounds.Freeze();
        return new DrawingBrush(new DrawingGroup
        {
            Children = { new GeometryDrawing(background, null, bounds), new GeometryDrawing(seasonal.Wash, null, bounds) }
        }) { Stretch = Stretch.Fill };
    }

    public void SetParticlesVisible(bool visible)
    {
        if (particlesVisible == visible)
            return;
        particlesVisible = visible;
        RefreshParticles();
    }

    private void RefreshParticles()
    {
        bool active = IsVisible && palette is not null && speed > 0 && particlesVisible &&
            density > 0 && particleOpacity > 0;
        if (active == subscribed || clock is null)
            return;
        subscribed = active;
        if (active)
            clock.Subscribe(Advance);
        else
        {
            clock.Unsubscribe(Advance);
            lastFrame = null;
            bassBurst = 0;
        }
        InvalidateVisual();
    }

    internal void ReactToBass(double accent)
    {
        if (subscribed && reactToBass && accent >= .25)
            bassBurst = Math.Max(bassBurst, accent);
    }

    private void Advance(TimeSpan time)
    {
        var elapsed = lastFrame is { } previous ? time - previous : TimeSpan.FromMilliseconds(40);
        if (elapsed.TotalMilliseconds < 40)
            return;
        lastFrame = time;
        double step = Math.Min(elapsed.TotalSeconds, .12) * speed;
        bassBurst *= Math.Exp(-Math.Min(elapsed.TotalSeconds, .12) * 7);
        particleTime += step;
        topEmblem.Advance(step);
        bottomEmblem.Advance(step);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        bool showParticles = density > 0 && particleOpacity > 0;
        double garlandOpacity = DrawGarlandOnSurface ? garlandBrightness * (1 - garlandContourShare) : 0;
        if (palette is not { } seasonal || (!showParticles && garlandOpacity == 0) ||
            RenderSize.Width < 48 || RenderSize.Height < 18)
            return;

        double width = RenderSize.Width;
        double height = RenderSize.Height;
        double radius = Math.Clamp(Radius, 0, Math.Min(width, height) / 2);
        if (cachedClip is not { } clip || clip.Size != RenderSize || clip.Radius != radius)
        {
            var geometry = new RectangleGeometry(new Rect(RenderSize), radius, radius);
            geometry.Freeze();
            cachedClip = (RenderSize, radius, geometry);
        }
        drawing.PushClip(cachedClip.Value.Geometry);

        if (garlandOpacity > 0)
            DrawGarland(drawing, radius, garlandOpacity);

        double inset = Math.Clamp(radius * .68, 8, width / 3);
        if (showParticles)
        {
            PaintEdgeEmblem(topEmblem, .65 - bassBurst * 2);
            if (density > 1)
                PaintEdgeEmblem(bottomEmblem, height - 5 - 7 * particleSize + bassBurst * 2);
            if (subscribed)
                DrawParticles(drawing, seasonal, width, height);
        }
        drawing.Pop();

        void PaintEdgeEmblem(EdgeEmblem emblem, double y)
        {
            double x = inset + (width - 2 * inset - 12) * emblem.Position;
            x += Math.CopySign(5 * bassBurst, x - width / 2);
            drawing.PushOpacity(particleOpacity * (subscribed ? emblem.Opacity : 1));
            DrawEmblem(drawing, seasonal, new Point(x, y), emblem.Scale * particleSize);
            drawing.DrawEllipse(seasonal.Secondary, null, new Point(x + 12 * particleSize, y + 2), 1.15, 1.15);
            drawing.Pop();
        }
    }

    private void DrawGarland(DrawingContext drawing, double radius, double opacity)
    {
        if (cachedGarland is not { } cached || cached.Size != RenderSize || cached.Radius != radius ||
            cached.BottomInset != GarlandBottomInset || cached.Spacing != garlandSpacing)
        {
            var art = BuildGarland(RenderSize, radius, GarlandBottomInset, garlandSpacing);
            cached = (RenderSize, radius, GarlandBottomInset, garlandSpacing, art);
            cachedGarland = cached;
        }
        drawing.PushOpacity(opacity);
        drawing.DrawDrawing(cached.Art);
        drawing.Pop();
    }

    internal static DrawingGroup BuildGarland(Size size, double radius, double bottomInset, int spacing)
    {
        const double left = 4.5;
        const double top = 2.5;
        double right = Math.Max(left + 1, size.Width - left);
        double bottom = Math.Max(top + 6, size.Height - bottomInset - 6.5);
        double corner = Math.Clamp(radius * .68, 5, 12);
        double sag = Math.Clamp((bottom - top) * .11, 1.4, 4);
        double from = left + corner;
        double to = right - corner;
        int spanCount = Math.Clamp((int)Math.Round((to - from) / 86), 1, 9);
        var wire = new StreamGeometry();
        using (var cord = wire.Open())
        {
            cord.BeginFigure(new Point(from, top), isFilled: false, isClosed: true);
            AddSwags(from, to, top, sag);
            cord.QuadraticBezierTo(new Point(right, top), new Point(right, (top + bottom) / 2), true, false);
            cord.QuadraticBezierTo(new Point(right, bottom), new Point(to, bottom), true, false);
            AddSwags(to, from, bottom, sag * .82);
            cord.QuadraticBezierTo(new Point(left, bottom), new Point(left, (top + bottom) / 2), true, false);
            cord.QuadraticBezierTo(new Point(left, top), new Point(from, top), true, false);

            void AddSwags(double start, double end, double y, double depth)
            {
                double x = start;
                for (int index = 0; index < spanCount; index++)
                {
                    double next = start + (end - start) * (index + 1) / spanCount;
                    double span = next - x;
                    double mid = x + span / 2;
                    cord.BezierTo(new Point(x + span * .18, y), new Point(mid - span * .18, y + depth),
                        new Point(mid, y + depth), true, false);
                    cord.BezierTo(new Point(mid + span * .18, y + depth), new Point(next - span * .18, y),
                        new Point(next, y), true, false);
                    x = next;
                }
            }
        }
        var path = PathGeometry.CreateFromGeometry(wire);
        double perimeter = 2 * (right - left + bottom - top);
        int count = Math.Clamp((int)Math.Round(perimeter / spacing), 6, 96);
        var art = new DrawingGroup();
        using (var layer = art.Open())
        {
            layer.DrawGeometry(null, GarlandCord, wire);
            for (int index = 0; index < count; index++)
            {
                double stagger = Math.Sin(index * 2.399) * .10;
                path.GetPointAtFractionLength((index + .5) / count, out var point, out _);
                var bulb = new Point(point.X, point.Y + 1.9);
                DrawGarlandBulb(layer, index, point, bulb, stagger);
            }
        }
        art.Freeze();
        return art;
    }

    internal static void DrawGarlandBulb(DrawingContext drawing, int index, Point hook, Point bulb, double stagger)
    {
        var light = GarlandLights[index % GarlandLights.Length];
        drawing.DrawLine(GarlandCord, hook, bulb);
        drawing.DrawEllipse(light.Halo, null, bulb, 4.4, 4.6);
        drawing.PushTransform(new RotateTransform(stagger * 76, bulb.X, bulb.Y));
        drawing.DrawEllipse(light.Core, null, bulb, 1.42, 2.14);
        drawing.Pop();
    }

    private static Pen CreateGarlandCord()
    {
        var cord = new Pen(new SolidColorBrush(Color.FromArgb(125, 143, 183, 172)), .85);
        cord.Freeze();
        return cord;
    }

    private static (Brush Core, Brush Halo) CreateGarlandLight(byte red, byte green, byte blue)
    {
        var core = new SolidColorBrush(Color.FromRgb(red, green, blue));
        var halo = new RadialGradientBrush(Color.FromArgb(158, red, green, blue), Color.FromArgb(0, red, green, blue));
        core.Freeze();
        halo.Freeze();
        return (core, halo);
    }

    private void DrawParticles(DrawingContext drawing, Palette seasonal, double width, double height)
    {
        for (int index = 0; index < density - 2; index++)
        {
            double phase = particleTime * (.14 + index * .012) + index * .37;
            phase -= Math.Floor(phase);
            double offset = Math.Sin(phase * Math.PI * 2 + index) * 2;
            double travel = 13 + phase * (width - 29);
            bool top = index % 2 == 0;
            double x = top ? travel : width - travel;
            x += Math.CopySign(9 * bassBurst, x - width / 2);
            double drift = offset + (top ? -1 : 1) * bassBurst * 4;
            var point = new Point(x, (top ? 1 : height - 5 - 3 * particleSize) + drift);
            drawing.PushOpacity(Math.Sin(phase * Math.PI) * particleOpacity * (.60 + .35 * bassBurst));
            DrawEmblem(drawing, seasonal, point, (.24 + index % 3 * .065) * particleSize);
            drawing.Pop();
        }
    }

    private static void DrawEmblem(DrawingContext drawing, Palette seasonal, Point location, double scale)
    {
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, location.X, location.Y));
        drawing.DrawGeometry(null, seasonal.Stroke, seasonal.Emblem);
        drawing.Pop();
    }

    private static Color ReadColor(string value, Color fallback) =>
        value.Length == 0 ? fallback : (Color)ColorConverter.ConvertFromString(value);

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Palette Create(int primary, int secondary, string shape) =>
        Create(Rgb(primary), Rgb(secondary), Geometry.Parse(shape), 100);

    private static Palette Create(Color primary, Color secondary, Geometry emblem, int intensity)
    {
        static Color ColorAt(Color color, int alpha) => Color.FromArgb((byte)alpha, color.R, color.G, color.B);
        Color WashTint(Color color, int alpha) => ColorAt(color, (int)Math.Round(alpha * intensity / 100d));
        var stroke = new Pen(new SolidColorBrush(ColorAt(primary, 215)), 1.85)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var dots = new SolidColorBrush(ColorAt(secondary, 172));
        var wash = new LinearGradientBrush
        {
            GradientStops =
            {
                new GradientStop(WashTint(primary, 62), 0),
                new GradientStop(WashTint(primary, 13), .27),
                new GradientStop(WashTint(secondary, 13), .73),
                new GradientStop(WashTint(secondary, 69), 1)
            },
            StartPoint = new Point(0, .5),
            EndPoint = new Point(1, .5)
        };
        stroke.Freeze();
        dots.Freeze();
        wash.Freeze();
        if (!emblem.IsFrozen)
            emblem.Freeze();
        return new Palette(stroke, dots, wash, emblem, (primary, secondary));
    }
}
