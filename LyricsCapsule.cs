using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Island;

internal sealed class LyricsCapsule : Window
{
    private readonly SeasonDecoration seasonDecoration = new() { IsHitTestVisible = false, DrawGarlandOnSurface = false };
    private readonly SeasonDecoration.EdgeGarland edgeGarland = new() { IsHitTestVisible = false };
    private readonly Grid capsuleRoot;
    private double garlandBleed;
    private readonly Grid contents = new();
    private IslandSettings? decorationSettings;
    private const double LineHeight = 18;
    private const double PreviewHeight = 17;
    private const double PreviewOpacity = .65;
    private const double WordEdgeSpace = 4;
    private const double WipeOutEnd = .23;
    private const double RevealStart = .52;
    private readonly Border surface;
    private readonly TextBlock line;
    private readonly TextBlock nextLine;
    private readonly TextBlock risingLine;
    private readonly StackPanel textRows;
    private readonly TranslateTransform riseOffset = new();
    private readonly ScaleTransform riseScale = new();
    private readonly LyricLineTransition lineTransition;
    private readonly KaraokeHighlight karaoke;
    private readonly Border wordGlow;
    private readonly TranslateTransform wordGlowOffset = new();
    private readonly RadialGradientBrush wordGlowFill = new()
    {
        GradientStops = [new(Colors.White, 0), new(Colors.Transparent, 1)]
    };
    private Run? wordGlowRun;
    private DispatcherOperation? wordGlowLayoutRefresh;
    private Size wordGlowLayout;
    private bool wordGlowEnabled;
    private bool puppetAttached;
    private ToolLookups.SongLine? wordGlowCue;
    private TimeSpan wordGlowEnd;
    private double wordEdgeRadius;
    private double attachedMusicEdge;
    private double wordGlowCenter, wordGlowFrom, wordGlowTarget, wordGlowStrength;
    private TimeSpan wordGlowDuration, wordGlowElapsed;
    private TimeSpan? lastWordGlowFrame;
    private (Size Size, double Radius, double X, double Span, double Depth)? wordEdgeShape;
    private readonly MainWindow island;
    private readonly ScaleTransform surfaceScale = new();
    private readonly GeometryDrawing attachedStrands = new() { Brush = Brushes.Black };
    private readonly GeometryDrawing attachedSeal = new() { Brush = Brushes.Black };
    private readonly RectangleGeometry attachedFillClip = new();
    private readonly DrawingBrush attachedFillMask = new()
    {
        ViewboxUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill
    };
    private (Size Size, double Formation, double Inlet, bool FromAbove)? attachedMaskFrame;
    private readonly SolidColorBrush lyricFill = new(Colors.Black);
    private readonly LinearGradientBrush glassFill = new()
    {
        StartPoint = new Point(.5, 0), EndPoint = new Point(.5, 1),
        GradientStops = [new(Colors.Black, 0), new(Colors.Black, .86), new(Colors.Black, 1)]
    };
    private Color baseFill;
    private bool afterglowEnabled;
    private bool glassEnabled;
    private bool nextLineEnabled;
    private string? upcomingLine;
    private string? wipeNext;
    private double previewRowOffset;
    private double outgoingOpacity;
    private IntPtr handle;
    private bool closed;
    private bool hiding;
    private TimeSpan fadeDuration;
    private TimeSpan fadeElapsed;
    private TimeSpan? lastFadeFrame;
    private double fadeFrom;
    private double fadeTo;
    private Action? fadeCompleted;
    private (ScreenRectangle Source, ScreenRectangle Area, bool CenterInArea)? attachment;
    private ScreenPoint? pausedAt;
    private ScreenPoint flightStart;
    private ScreenPoint flightEnd;
    private ScreenPoint flightPosition;
    private Size flightStartPixels;
    private Size flightEndPixels;
    private TimeSpan flightDuration;
    private TimeSpan? lastFlightFrame;
    private TimeSpan flightElapsed;
    private Size flightSizeFrom;
    private Size flightSizeTo;
    private bool moving;
    private string? wipeTarget;
    private readonly LinearGradientBrush wipeMask = new()
    {
        StartPoint = new Point(0, .5), EndPoint = new Point(1, .5),
        GradientStops = [new(Colors.Transparent, 0), new(Colors.White, 0), new(Colors.White, 1), new(Colors.Transparent, 1)]
    };
    private double visibleFrom;
    private double visibleTo = 1;
    private double outgoingFrom;
    private double outgoingTo;
    private bool replacingText;
    private double incomingSpring;
    private double outgoingPreviewOpacity;
    private TimeSpan previewFadeDuration;
    private TimeSpan previewElapsed;
    private TimeSpan? lastPreviewFrame;
    private double previewOpacityFrom;
    private double? previewShrinkFrom;
    private double previewShrinkTo;
    private TimeSpan karaokePosition;
    private TimeSpan? karaokeEnd;
    private TimeSpan? previousKaraokeEnd;
    internal ToolLookups.SongLine? KaraokeCue { get; private set; }

    public LyricsCapsule(MainWindow island)
    {
        this.island = island;
        Owner = island;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        MinWidth = 116;
        MaxHeight = LineHeight * 2 + 12;
        UseLayoutRounding = true;

        line = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 13.5,
            LineHeight = LineHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxHeight = LineHeight * 2,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        karaoke = new KaraokeHighlight(line, () => island.LyricTrackTint);
        lineTransition = new LyricLineTransition(line, RefreshKaraoke);
        line.SetResourceReference(TextBlock.ForegroundProperty, "IslandMuted");
        nextLine = new TextBlock
        {
            FontFamily = line.FontFamily, FontSize = 11.5, Height = PreviewHeight - 2,
            Margin = new Thickness(0, 2, 0, 0), TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed, Opacity = PreviewOpacity
        };
        nextLine.SetResourceReference(TextBlock.ForegroundProperty, "IslandMuted");
        risingLine = new TextBlock
        {
            FontFamily = line.FontFamily, FontSize = line.FontSize, TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new TransformGroup { Children = [riseScale, riseOffset] },
            RenderTransformOrigin = new Point(.5, 0), IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        risingLine.SetResourceReference(TextBlock.ForegroundProperty, "IslandText");
        textRows = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textRows.Children.Add(line);
        textRows.Children.Add(nextLine);
        contents.Children.Add(textRows);
        contents.Children.Add(risingLine);
        wordGlow = new Border
        {
            Height = 4,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, -8),
            Background = wordGlowFill,
            RenderTransform = wordGlowOffset,
            IsHitTestVisible = false,
            Visibility = Visibility.Hidden
        };
        contents.Children.Add(wordGlow);
        // The font's visible glyphs sit below the middle of its line box.
        contents.Margin = new Thickness(14, 4, 14, 8);
        surface = new Border { Child = new Grid { Children = { seasonDecoration, contents } }, ClipToBounds = true };
        surface.Background = lyricFill;
        surface.SizeChanged += (_, _) => RefreshWordEdge();
        capsuleRoot = new Grid { Children = { edgeGarland, surface }, RenderTransform = surfaceScale,
            RenderTransformOrigin = new Point(.5, .5) };
        Content = capsuleRoot;
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            DesktopPlacement.ConfigureToolWindow(handle, clickThrough: true);
            UpdateRenderMode();
        };
        Closed += (_, _) =>
        {
            closed = true;
            wordGlowLayoutRefresh?.Abort();
            StopFlight();
            StopFade();
            StopPreviewRetirement();
            StopWordGlowSlide();
        };
        SizeChanged += (_, _) =>
        {
            if (attachment is { } placement)
                Position(placement.Source, placement.Area, placement.CenterInArea);
        };
    }

    public void UpdateRenderMode()
    {
        SetReducedDecorationMotion(island.FullscreenEffectsReduced);
        // These small layered windows use the same renderer on the desktop and in games.
        IslandMotion.ApplyRenderMode(handle, software: true);
        RefreshAfterglow();
    }

    public void ApplySettings(IslandSettings settings)
    {
        IslandPalette.Apply(Resources, settings);
        baseFill = ((SolidColorBrush)Resources["IslandFill"]).Color;
        bool wordStyleChanged = wordGlowEnabled != settings.LyricsWordGlow;
        wordGlowEnabled = settings.LyricsWordGlow;
        afterglowEnabled = settings.LyricsAfterglow && !wordGlowEnabled;
        glassEnabled = settings.LyricsGlass && !wordGlowEnabled;
        bool showPreview = settings.LyricsNextLine && !wordGlowEnabled;
        bool previewChanged = nextLineEnabled != showPreview;
        nextLineEnabled = showPreview;
        double edgeSpace = wordGlowEnabled ? WordEdgeSpace : 0;
        var profile = settings.ActiveSeasonProfile;
        bool hasGarland = settings.SeasonalStyle == "winter" && profile.GarlandEnabled && profile.GarlandBrightness > 0;
        double previousBleed = garlandBleed;
        garlandBleed = hasGarland ? SeasonDecoration.EdgeGarland.Bleed : 0;
        MinWidth = 116 + 2 * garlandBleed;
        if (double.IsFinite(MaxWidth))
            MaxWidth += 2 * (garlandBleed - previousBleed);
        MaxHeight = LineHeight * 2 + 12 + edgeSpace + (nextLineEnabled ? PreviewHeight : 0) + 2 * garlandBleed;
        surface.Margin = new Thickness(garlandBleed);
        contents.Margin = new Thickness(14, 4, 14, 8 + edgeSpace);
        IslandMotion.SetSpeed(this, settings.Animate ? settings.AnimationSpeed : 0);
        RefreshAfterglow();
        Topmost = settings.AlwaysOnTop || island.MinecraftOverlayActive;
        Opacity = settings.IslandOpacity / 100d;
        wordEdgeRadius = 9 * settings.CornerRoundness / 100d;
        surface.CornerRadius = new CornerRadius(wordGlowEnabled ? 0 : 15 * settings.CornerRoundness / 100d);
        seasonDecoration.Radius = 15 * settings.CornerRoundness / 100d;
        edgeGarland.Apply(profile, hasGarland, wordGlowEnabled ? wordEdgeRadius : surface.CornerRadius.TopLeft, AttachedBottomInset);
        SetGarlandMotion(settings, island.FullscreenEffectsReduced);
        decorationSettings = settings;
        seasonDecoration.Apply(settings, island.MotionFrames, island.FullscreenEffectsReduced);
        surface.Background = seasonDecoration.TintBackground(glassEnabled ? glassFill : lyricFill);
        if (wordStyleChanged && wipeTarget is not null)
        {
            StopFlight();
            FinishWipe();
        }
        if ((wordStyleChanged || previewChanged) && IsVisible && wipeTarget is null)
            UpdatePreviewLayout(line.Text);
        RefreshWordGlow();
        if (IslandMotion.Duration(this, 1) == TimeSpan.Zero)
        {
            if (flightDuration > TimeSpan.Zero && moving)
                MoveCapsule(flightEnd);
            StopFlight();
            FinishWipe();
            if (hiding)
                HideLine(animate: false);
            else
                AnimateSurface(1, TimeSpan.Zero);
        }
    }

    public void ShowLine(string text, ScreenRectangle source, ScreenRectangle area, bool centerInArea = false)
    {
        Present(text, area);
        Position(source, area, centerInArea);
    }

    public void ShowAttached(string text, ScreenRectangle area)
    {
        puppetAttached = true;
        if (decorationSettings is { } settings)
            edgeGarland.Apply(settings.ActiveSeasonProfile, garlandBleed > 0,
                wordGlowEnabled ? wordEdgeRadius : surface.CornerRadius.TopLeft, AttachedBottomInset);
        seasonDecoration.SetParticlesVisible(false);
        Present(text, area);
        StopFade();
        attachedFillMask.Drawing = new DrawingGroup
        {
            ClipGeometry = attachedFillClip,
            Children = [attachedStrands, attachedSeal]
        };
        capsuleRoot.Opacity = 0;
        textRows.Opacity = 0;
    }

    internal void SetAttachmentDraggable(bool enabled) =>
        DesktopPlacement.ConfigureToolWindow(handle, clickThrough: !enabled);

    public void PlaceAttached(ScreenPoint position, double formation, double textOpacity, bool fromAbove, double inletX = .5)
    {
        if (!TryGetBounds(out var bounds) || bounds.Left != position.X || bounds.Top != position.Y)
            MoveCapsule(position);
        capsuleRoot.Opacity = formation > 0 ? 1 : 0;
        edgeGarland.SetFormation(formation);
        seasonDecoration.SetParticlesVisible(formation >= LyricRegrowth.Settled);
        if (formation is > 0 and < LyricRegrowth.Settled && surface.ActualWidth > 0 && surface.ActualHeight > 0)
        {
            var full = surface.RenderSize;
            double inset = fromAbove ? 0 : AttachedBottomInset;
            var size = new Size(full.Width, Math.Max(1, full.Height - inset));
            double step = Math.Floor(formation * 120) / 120;
            var frame = (size, step, inletX, fromAbove);
            if (attachedMaskFrame != frame)
            {
                attachedMaskFrame = frame;
                var (strands, seal) = LyricRegrowth.Build(size, step, inletX, fromAbove);
                attachedStrands.Geometry = strands;
                attachedSeal.Geometry = seal;
                attachedFillClip.Rect = LyricRegrowth.Envelope(size, step, inletX, fromAbove);
                attachedFillMask.Viewbox = new Rect(full);
            }
            surface.OpacityMask = attachedFillMask;
        }
        else
            surface.OpacityMask = null;
        textRows.Opacity = textOpacity * IslandMotion.SmoothStep((formation - .80) / .20);
    }

    internal double AttachedBottomInset => wordGlowEnabled || puppetAttached ? WordEdgeSpace : 0;

    internal void SetReducedDecorationMotion(bool reduced)
    {
        if (decorationSettings is { } settings)
        {
            seasonDecoration.SetMotion(settings, reduced);
            SetGarlandMotion(settings, reduced);
        }
    }

    private void SetGarlandMotion(IslandSettings settings, bool reduced) =>
        edgeGarland.SetMotion(island.MotionFrames, settings.Animate && !reduced &&
            SystemParameters.ClientAreaAnimation ? settings.AnimationSpeed : 0);

    internal void ReactToBass(double accent) => seasonDecoration.ReactToBass(accent);

    public void SetAttachedMusicEdge(double impact)
    {
        if (attachedMusicEdge == impact)
            return;
        attachedMusicEdge = impact;
        RefreshWordEdge();
    }

    public void SetNextLine(string? text) => upcomingLine = text;

    public void RetirePreview()
    {
        if (upcomingLine is null)
            return;
        upcomingLine = null;
        if (nextLine.Visibility != Visibility.Visible)
            return;

        var fadeDuration = IslandMotion.Duration(this, 285);
        if (!IsVisible || fadeDuration == TimeSpan.Zero || nextLine.Opacity <= 0)
        {
            CollapsePreview();
            return;
        }

        previewOpacityFrom = nextLine.Opacity;
        previewFadeDuration = TimeSpan.FromMilliseconds(Math.Max(275, fadeDuration.TotalMilliseconds));
        island.MotionFrames.Subscribe(AdvancePreviewRetirement);
    }

    private void AdvancePreviewRetirement(TimeSpan now)
    {
        if (previewFadeDuration == TimeSpan.Zero)
            return;
        if (lastPreviewFrame is { } previous)
            previewElapsed += TimeSpan.FromMilliseconds(Math.Clamp((now - previous).TotalMilliseconds, 0, 18));
        lastPreviewFrame = now;
        if (previewElapsed < previewFadeDuration)
        {
            nextLine.Opacity = previewOpacityFrom * (1 - IslandMotion.SmoothStep(previewElapsed / previewFadeDuration));
            return;
        }

        nextLine.Opacity = 0;
        if (wipeTarget is not null)
            return;
        if (previewShrinkFrom is null)
        {
            previewShrinkFrom = surface.Height;
            previewShrinkTo = MeasureContent(line.Text, surface.Width).Height;
            textRows.VerticalAlignment = VerticalAlignment.Top;
            previewElapsed = previewFadeDuration;
        }
        double shrink = IslandMotion.SmoothStep((previewElapsed - previewFadeDuration).TotalMilliseconds / 145);
        surface.Height = previewShrinkFrom.Value + (previewShrinkTo - previewShrinkFrom.Value) * shrink;
        if (shrink >= 1)
            CollapsePreview();
    }

    private void CollapsePreview()
    {
        ShowPreview(null);
        if (wipeTarget is null)
            surface.Height = MeasureContent(line.Text, surface.Width).Height;
    }

    private void StopPreviewRetirement()
    {
        if (previewFadeDuration == TimeSpan.Zero)
            return;
        island.MotionFrames.Unsubscribe(AdvancePreviewRetirement);
        previewFadeDuration = previewElapsed = TimeSpan.Zero;
        lastPreviewFrame = null;
        previewShrinkFrom = null;
        textRows.VerticalAlignment = VerticalAlignment.Center;
    }

    private string? PreviewText => nextLineEnabled ? upcomingLine : null;

    private void UpdatePreviewLayout(string text)
    {
        ShowPreview(PreviewText);
        SetSurfaceSize(MeasureContent(text, MaxWidth - 2 * garlandBleed));
    }

    private void ShowPreview(string? text)
    {
        StopPreviewRetirement();
        nextLine.Text = text ?? "";
        nextLine.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        nextLine.Opacity = PreviewOpacity;
    }

    public void Scatter(string text, ScreenRectangle area, IReadOnlyList<ScreenRectangle> occupied,
        (ScreenPoint Point, int MaxDistance)? nearCursor)
    {
        if (nearCursor is { } cursor)
        {
            var (width, height, scale) = MeasureAtCursor(text, area, cursor.Point);
            Present(text, area, scale);
            MoveCapsule(FindOpenPosition(area, width, height, occupied, nearCursor));
            return;
        }

        Present(text, area);
        if (TryGetBounds(out var own))
            MoveCapsule(FindOpenPosition(area, own.Width, own.Height, occupied));
    }

    public void Reuse(string text, ScreenRectangle area, List<ScreenRectangle> occupied,
        (ScreenPoint Point, int MaxDistance)? nearCursor, double spring = 0)
    {
        StopFlight();
        if (!TryGetBounds(out var own))
        {
            Scatter(text, area, occupied, nearCursor);
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var measured = MeasureContent(text, MaxWidth - 2 * garlandBleed);
        int width = (int)Math.Ceiling(measured.Width * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(measured.Height * dpi.DpiScaleY);
        if (nearCursor is { } cursor)
        {
            var measurement = MeasureAtCursor(text, area, cursor.Point);
            width = measurement.Width;
            height = measurement.Height;
                MaxWidth = MaxWidthFor(area, measurement.Scale) + 2 * garlandBleed;
        }
        occupied.Add(own);
        var target = FindOpenPosition(area, width, height, occupied, nearCursor);
        double distance = new Vector(target.X - own.Left, target.Y - own.Top).Length / dpi.DpiScaleX;
        var duration = IslandMotion.Duration(this, Math.Clamp(305 + distance * .17, 340, 620));
        if (duration == TimeSpan.Zero)
        {
            FinishWipe();
            lineTransition.Show(text, immediate: true);
            UpdatePreviewLayout(text);
            UpdateLayout();
            MoveCapsule(target);
            return;
        }

        flightStart = new ScreenPoint(own.Left, own.Top);
        flightPosition = flightStart;
        flightEnd = target;
        flightStartPixels = new Size(own.Width, own.Height);
        flightEndPixels = new Size(width, height);
        BeginLineChange(text, duration, moves: true, spring);
    }

    private void BeginLineChange(string text, TimeSpan duration, bool moves, double spring = 0)
    {
        StopFlight();
        StopPreviewRetirement();
        moving = moves;
        flightSizeFrom = surface.RenderSize;
        flightSizeTo = MeasureContent(text, MaxWidth - 2 * garlandBleed);
        double sizeChange = Math.Max(Math.Abs(flightSizeTo.Width - flightSizeFrom.Width),
            Math.Abs(flightSizeTo.Height - flightSizeFrom.Height));
        var resizeDuration = IslandMotion.Duration(this, 335 + sizeChange * .9);
        flightDuration = !island.FullscreenEffectsReduced && resizeDuration > duration ? resizeDuration : duration;
        SetSurfaceSize(flightSizeFrom);
        wipeTarget = text;
        RefreshWordGlow();
        wipeNext = PreviewText;
        incomingSpring = spring;
        replacingText = false;
        outgoingFrom = visibleFrom;
        outgoingTo = visibleTo;
        outgoingOpacity = line.Opacity;
        outgoingPreviewOpacity = nextLine.Opacity;
        bool samePreview = nextLine.Visibility == Visibility.Visible && nextLine.Text == text && nextLine.Opacity > 0;
        bool promote = !moves && nextLineEnabled && !island.FullscreenEffectsReduced && samePreview;
        risingLine.Text = promote ? text : "";
        risingLine.Visibility = promote ? Visibility.Visible : Visibility.Collapsed;
        if (promote)
        {
            previewRowOffset = line.ActualHeight + nextLine.Margin.Top;
            riseOffset.Y = previewRowOffset;
            riseScale.ScaleX = riseScale.ScaleY = nextLine.FontSize / risingLine.FontSize;
            risingLine.Opacity = nextLine.Opacity;
            nextLine.Opacity = 0;
        }
        island.MotionFrames.Subscribe(MoveAlongFlight);
    }

    public void PauseScatter(bool animate = true)
    {
        if (pausedAt is not null)
        {
            if (!animate)
                HideLine(animate: false);
            return;
        }
        if (!TryGetBounds(out var bounds))
            return;
        pausedAt = new ScreenPoint(bounds.Left, bounds.Top);
        StopFlight();
        HideLine(animate);
    }

    public void ResumeScatter()
    {
        if (pausedAt is not { } position)
            return;
        pausedAt = null;
        if (!IsVisible)
        {
            capsuleRoot.Opacity = 0;
            Show();
        }
        FinishWipe();
        MoveCapsule(position);
        hiding = false;
        AnimateSurface(1, IslandMotion.Duration(this, 265));
    }

    public void UpdateKaraoke(TimeSpan position)
    {
        karaokePosition = position;
        RefreshKaraoke();
    }

    public void SetKaraokeCue(ToolLookups.SongLine? cue, TimeSpan? end)
    {
        if (KaraokeCue == cue)
            return;
        previousKaraokeEnd = attachment is not null && cue is not null && KaraokeCue?.Time < cue.Time ? karaokeEnd : null;
        KaraokeCue = cue;
        karaokeEnd = end;
    }

    private void RefreshKaraoke()
    {
        karaoke.Update(wipeTarget is null || replacingText ? KaraokeCue : null, karaokePosition);
        RefreshWordGlow();
        RefreshAfterglow();
    }

    private void RefreshWordGlow()
    {
        if (!wordGlowEnabled || wipeTarget is not null)
        {
            HideWordGlow();
            return;
        }
        if (karaoke.ActiveWord is not { } active)
        {
            // Keep a short bridge between nearby words so a tiny timestamp gap doesn't interrupt the slide.
            var bridgeEnd = wordGlowEnd + TimeSpan.FromMilliseconds(110);
            if (wordGlow.Visibility == Visibility.Visible && KaraokeCue == wordGlowCue &&
                karaokePosition >= wordGlowEnd && karaokePosition < bridgeEnd &&
                KaraokeCue?.Words?.Any(word => word.Start >= wordGlowEnd && word.Start < bridgeEnd &&
                    !string.IsNullOrWhiteSpace(word.Text)) == true)
            {
                wordGlowStrength = .68;
                UpdateWordGlowVisuals();
            }
            else
                HideWordGlow();
            return;
        }

        var layout = line.RenderSize;
        if (active.Run != wordGlowRun || layout != wordGlowLayout)
        {
            if (!line.IsArrangeValid)
            {
                wordGlowLayoutRefresh ??= Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
                {
                    wordGlowLayoutRefresh = null;
                    if (!closed && IsVisible && line.IsArrangeValid)
                        RefreshWordGlow();
                }));
                return;
            }

            string text = active.Word.Text;
            var start = active.Run.ContentStart.GetPositionAtOffset(text.Length - text.TrimStart().Length);
            var end = active.Run.ContentStart.GetPositionAtOffset(text.TrimEnd().Length);
            Rect first = start?.GetCharacterRect(LogicalDirection.Forward) ?? Rect.Empty;
            Rect last = end?.GetCharacterRect(LogicalDirection.Backward) ?? Rect.Empty;
            if (first.IsEmpty || last.IsEmpty)
            {
                HideWordGlow();
                return;
            }

            // A long word can wrap. Keep the accent under the part on the last visual line.
            Rect bounds = Math.Abs(first.Top - last.Top) < 1 ? Rect.Union(first, last) : last;
            double center = bounds.Left + bounds.Width / 2;
            if (center < 0 || center > layout.Width)
            {
                HideWordGlow();
                return;
            }
            wordGlow.Width = Math.Clamp(bounds.Width * .8, 16, 42);
            MoveWordGlow(center, active.Run != wordGlowRun);
            wordGlowRun = active.Run;
            wordGlowLayout = layout;
        }
        wordGlowCue = KaraokeCue;
        wordGlowEnd = active.Word.End;

        Color tint = TintFill(island.LyricAfterglowColor, Colors.White, .36);
        if (wordGlowFill.GradientStops[0].Color != tint)
        {
            wordGlowFill.GradientStops[0].Color = tint;
            wordGlowFill.GradientStops[1].Color = Color.FromArgb(0, tint.R, tint.G, tint.B);
        }
        double attack = (karaokePosition - active.Word.Start).TotalMilliseconds / 45;
        double release = (active.Word.End - karaokePosition).TotalMilliseconds / 65;
        bool animate = IslandMotion.Duration(this, 1) > TimeSpan.Zero;
        wordGlowStrength = animate
            ? .94 * IslandMotion.SmoothStep(Math.Min(attack, release))
            : .94;
        wordGlow.Visibility = Visibility.Visible;
        if (!animate && wordGlowDuration > TimeSpan.Zero)
        {
            StopWordGlowSlide();
            wordGlowCenter = wordGlowTarget;
        }
        UpdateWordGlowVisuals();
    }

    private void HideWordGlow()
    {
        StopWordGlowSlide();
        wordGlow.Visibility = Visibility.Hidden;
        wordGlowRun = null;
        wordGlowStrength = 0;
        RefreshWordEdge();
    }

    private void MoveWordGlow(double center, bool newWord)
    {
        double previousCenter = wordGlowCenter;
        StopWordGlowSlide();
        wordGlowTarget = center;
        wordGlowDuration = newWord && wordGlow.Visibility == Visibility.Visible &&
            Math.Abs(previousCenter - center) > 1 ? IslandMotion.Duration(this, 105) : TimeSpan.Zero;
        if (wordGlowDuration == TimeSpan.Zero)
        {
            wordGlowCenter = center;
            return;
        }
        wordGlowFrom = previousCenter;
        island.MotionFrames.Subscribe(AdvanceWordGlow);
    }

    private void AdvanceWordGlow(TimeSpan now)
    {
        if (closed || wordGlowDuration == TimeSpan.Zero)
            return;
        if (lastWordGlowFrame is { } previous)
            wordGlowElapsed += TimeSpan.FromMilliseconds(Math.Min(25, (now - previous).TotalMilliseconds));
        lastWordGlowFrame = now;
        double progress = IslandMotion.SmoothStep(wordGlowElapsed / wordGlowDuration);
        wordGlowCenter = wordGlowFrom + (wordGlowTarget - wordGlowFrom) * progress;
        if (progress >= 1)
            StopWordGlowSlide();
        UpdateWordGlowVisuals();
    }

    private void StopWordGlowSlide()
    {
        if (wordGlowDuration > TimeSpan.Zero)
            island.MotionFrames.Unsubscribe(AdvanceWordGlow);
        wordGlowDuration = wordGlowElapsed = TimeSpan.Zero;
        lastWordGlowFrame = null;
    }

    private void UpdateWordGlowVisuals()
    {
        wordGlowOffset.X = wordGlowCenter - wordGlow.Width / 2;
        wordGlow.Opacity = wordGlowDuration > TimeSpan.Zero ? Math.Max(.68, wordGlowStrength) : wordGlowStrength;
        RefreshWordEdge();
    }

    private void RefreshWordEdge()
    {
        if (!wordGlowEnabled && !puppetAttached)
        {
            if (wordEdgeShape is not null)
                surface.Clip = null;
            wordEdgeShape = null;
            return;
        }

        var size = surface.RenderSize;
        double bottom = size.Height - WordEdgeSpace;
        if (size.Width <= 0 || bottom <= 0)
            return;
        double requestedRadius = wordGlowEnabled ? wordEdgeRadius : surface.CornerRadius.BottomLeft;
        double radius = Math.Min(requestedRadius, Math.Min(size.Width, bottom) / 2);
        bool lit = wordGlow.Visibility == Visibility.Visible;
        double depth = Math.Round(((lit ? wordGlow.Opacity * 3.5 : 0) * (1 - attachedMusicEdge) +
            WordEdgeSpace * attachedMusicEdge) * 2) / 2;
        double span = depth > 0 ? (lit ? wordGlow.Width + 12 : 36) : 0;
        double center = lit ? wordGlowCenter + contents.Margin.Left : size.Width / 2;
        double x = span > 0 ? Math.Clamp(Math.Round(center * 2) / 2,
            radius, size.Width - radius) : 0;
        var shape = (size, radius, x, span, depth);
        if (wordEdgeShape == shape)
            return;
        wordEdgeShape = shape;
        var outline = new StreamGeometry();
        using (var path = outline.Open())
        {
            var corner = new Size(radius, radius);
            path.BeginFigure(new Point(radius, 0), isFilled: true, isClosed: true);
            path.LineTo(new Point(size.Width - radius, 0), true, false);
            path.ArcTo(new Point(size.Width, radius), corner, 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(size.Width, bottom - radius), true, false);
            path.ArcTo(new Point(size.Width - radius, bottom), corner, 0, false, SweepDirection.Clockwise, true, false);
            if (span > 0)
            {
                double right = Math.Min(span, size.Width - radius - x);
                double left = Math.Min(span, x - radius);
                path.LineTo(new Point(x + right, bottom), true, false);
                path.BezierTo(new Point(x + right * .55, bottom), new Point(x + right * .35, bottom + depth),
                    new Point(x, bottom + depth), true, false);
                path.BezierTo(new Point(x - left * .35, bottom + depth), new Point(x - left * .55, bottom),
                    new Point(x - left, bottom), true, false);
            }
            path.LineTo(new Point(radius, bottom), true, false);
            path.ArcTo(new Point(0, bottom - radius), corner, 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(0, radius), true, false);
            path.ArcTo(new Point(radius, 0), corner, 0, false, SweepDirection.Clockwise, true, false);
        }
        outline.Freeze();
        surface.Clip = outline;
    }

    private void RefreshAfterglow()
    {
        double glow = afterglowEnabled && !island.FullscreenEffectsReduced && IslandMotion.Duration(this, 1) > TimeSpan.Zero &&
            (wipeTarget is null || replacingText)
            ? Math.Max(TailAt(karaokeEnd), TailAt(previousKaraokeEnd))
            : 0;
        Color color = glow > 0 ? TintFill(baseFill, island.LyricAfterglowColor, glow * .15) : baseFill;
        if (lyricFill.Color != color)
            lyricFill.Color = color;
        if (glassEnabled)
        {
            // Keep the cover color in the material's inner edge rather than washing out the text.
            Color glass = Color.FromArgb(SystemParameters.HighContrast ? (byte)255 : (byte)218,
                baseFill.R, baseFill.G, baseFill.B);
            glassFill.GradientStops[0].Color = glass;
            glassFill.GradientStops[1].Color = glass;
            glassFill.GradientStops[2].Color = TintFill(glass, island.LyricAfterglowColor, .18 + glow * .10);
        }
    }

    private double TailAt(TimeSpan? end)
    {
        if (end is not { } time)
            return 0;
        double elapsed = (karaokePosition - time).TotalSeconds;
        return IslandMotion.SmoothStep(elapsed / .10) * (1 - IslandMotion.SmoothStep(elapsed / 1.0));
    }

    private static Color TintFill(Color fill, Color tint, double amount) => Color.FromArgb(fill.A,
        (byte)(fill.R + (tint.R - fill.R) * amount),
        (byte)(fill.G + (tint.G - fill.G) * amount),
        (byte)(fill.B + (tint.B - fill.B) * amount));

    private void MoveAlongFlight(TimeSpan now)
    {
        if (flightDuration == TimeSpan.Zero)
            return;
        if (lastFlightFrame is { } previous)
            flightElapsed += now - previous;
        lastFlightFrame = now;
        double progress = Math.Clamp(flightElapsed / flightDuration, 0, 1);
        double eased = IslandMotion.SmoothStep(progress);
        double swapAt = moving ? Math.Min(RevealStart, 105 / flightDuration.TotalMilliseconds) : RevealStart;
        double resizeFrom = moving ? 0 : WipeOutEnd;
        if (!island.FullscreenEffectsReduced && progress >= resizeFrom && progress < swapAt)
        {
            double resize = IslandMotion.SmoothStep((progress - resizeFrom) / (swapAt - resizeFrom));
            double width = flightSizeFrom.Width + (flightSizeTo.Width - flightSizeFrom.Width) * resize;
            double height = flightSizeFrom.Height + (flightSizeTo.Height - flightSizeFrom.Height) * resize;
            // Keep the outgoing text from reflowing or clipping before the new line takes over.
            SetSurfaceSize(moving ? new Size(Math.Max(width, flightSizeFrom.Width), Math.Max(height, flightSizeFrom.Height))
                : new Size(width, height));
        }
        if (moving)
            AdvanceMovingLine(progress, swapAt);
        else
            AdvanceWipe(progress);
        if (moving)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var position = progress >= 1 ? flightEnd : new ScreenPoint(
                InterpolateOrigin(flightStart.X, flightEnd.X, flightStartPixels.Width, flightEndPixels.Width,
                    surface.Width * dpi.DpiScaleX, eased),
                InterpolateOrigin(flightStart.Y, flightEnd.Y, flightStartPixels.Height, flightEndPixels.Height,
                    surface.Height * dpi.DpiScaleY, eased));
            if (position != flightPosition)
            {
                MoveCapsule(position);
                flightPosition = position;
            }
        }
        if (progress >= 1)
        {
            StopFlight();
            FinishWipe();
        }
    }

    private static int InterpolateOrigin(int start, int end, double startSize, double endSize, double currentSize, double progress)
    {
        double startCenter = start + startSize / 2;
        double endCenter = end + endSize / 2;
        return (int)Math.Round(startCenter + (endCenter - startCenter) * progress - currentSize / 2);
    }

    private void AdvanceMovingLine(double progress, double swapAt)
    {
        if (wipeTarget is not { } text)
            return;

        const double handoffOpacity = .74;
        line.OpacityMask = null;
        if (progress < swapAt)
        {
            double fade = IslandMotion.SmoothStep(progress / swapAt);
            line.Opacity = outgoingOpacity + (handoffOpacity - outgoingOpacity) * fade;
            if (previewFadeDuration == TimeSpan.Zero)
                nextLine.Opacity = outgoingPreviewOpacity * (1 - fade);
            return;
        }

        double fadeInLength = Math.Min(1 - swapAt, 120 / flightDuration.TotalMilliseconds);
        double reveal = IslandMotion.SmoothStep((progress - swapAt) / fadeInLength);
        if (!island.FullscreenEffectsReduced)
            SetSurfaceSize(new Size(
                flightSizeTo.Width + Math.Max(0, flightSizeFrom.Width - flightSizeTo.Width) * (1 - reveal),
                flightSizeTo.Height + Math.Max(0, flightSizeFrom.Height - flightSizeTo.Height) * (1 - reveal)));
        if (!replacingText)
            SwapLine(text);

        line.Opacity = handoffOpacity + (1 - handoffOpacity) * reveal;
        if (previewFadeDuration == TimeSpan.Zero)
            nextLine.Opacity = PreviewText is null ? 0 : PreviewOpacity * reveal;
    }

    private void StopFlight()
    {
        if (flightDuration > TimeSpan.Zero)
            island.MotionFrames.Unsubscribe(MoveAlongFlight);
        flightDuration = TimeSpan.Zero;
        flightElapsed = TimeSpan.Zero;
        lastFlightFrame = null;
    }

    private void AdvanceWipe(double progress)
    {
        const double fullyVisibleAt = .91;
        if (wipeTarget is not { } text)
            return;
        bool promoting = risingLine.Visibility == Visibility.Visible;
        double rise = IslandMotion.SmoothStep(progress / .66);
        double handoff = IslandMotion.SmoothStep((progress - RevealStart) / .30);
        if (promoting)
        {
            riseOffset.Y = previewRowOffset * (1 - rise);
            double ratio = nextLine.FontSize / risingLine.FontSize;
            riseScale.ScaleX = riseScale.ScaleY = ratio + (1 - ratio) * rise;
            risingLine.Opacity = (PreviewOpacity + (.91 - PreviewOpacity) * rise) * (1 - handoff);
        }
        if (!replacingText && previewFadeDuration == TimeSpan.Zero)
            nextLine.Opacity = promoting ? 0 : PreviewOpacity * (1 - IslandMotion.SmoothStep(progress / WipeOutEnd));
        if (progress < WipeOutEnd)
        {
            double part = IslandMotion.SmoothStep(progress / WipeOutEnd);
            SetWipe(outgoingFrom + (outgoingTo - outgoingFrom) * part, outgoingTo);
            return;
        }
        if (progress < RevealStart)
        {
            SetWipe(0, 0);
            return;
        }
        if (!replacingText)
        {
            SetWipe(0, 0);
            SwapLine(text);
        }
        if (promoting)
        {
            SetWipe(0, 1);
            line.Opacity = handoff;
        }
        else
        {
            double reveal = IslandMotion.SmoothStep((progress - RevealStart) / (fullyVisibleAt - RevealStart));
            SetWipe(0, reveal);
        }
        if (previewFadeDuration == TimeSpan.Zero)
            nextLine.Opacity = PreviewOpacity * IslandMotion.SmoothStep((progress - .64) / .30);
    }

    private void SwapLine(string text)
    {
        if (!moving || island.FullscreenEffectsReduced)
            SetSurfaceSize(flightSizeTo);
        replacingText = true;
        lineTransition.Show(text, immediate: true);
        if (previewFadeDuration == TimeSpan.Zero)
        {
            ShowPreview(PreviewText);
            nextLine.Opacity = 0;
        }
        if (incomingSpring > 0 && !island.FullscreenEffectsReduced)
            SpringIn(incomingSpring, IslandMotion.Duration(this, 250), surfaceScale.ScaleX);
        incomingSpring = 0;
        UpdateLayout();
    }

    private void SetWipe(double from, double to)
    {
        if (visibleFrom == from && visibleTo == to && line.OpacityMask is not null)
            return;
        visibleFrom = from;
        visibleTo = to;
        if (to <= from)
        {
            line.OpacityMask = Brushes.Transparent;
            return;
        }
        double feather = Math.Min(.18, 9 / Math.Max(1, line.ActualWidth));
        wipeMask.GradientStops[0].Offset = from - feather;
        wipeMask.GradientStops[1].Offset = from;
        wipeMask.GradientStops[2].Offset = to;
        wipeMask.GradientStops[3].Offset = to + feather;
        line.OpacityMask = wipeMask;
    }

    private void FinishWipe()
    {
        string? text = wipeTarget is not null && !replacingText ? wipeTarget : null;
        if (wipeTarget is not null && previewFadeDuration == TimeSpan.Zero)
        {
            ShowPreview(PreviewText);
            SetSurfaceSize(wipeNext == PreviewText ? flightSizeTo : MeasureContent(wipeTarget, MaxWidth - 2 * garlandBleed));
        }
        wipeTarget = null;
        wipeNext = null;
        incomingSpring = 0;
        risingLine.Visibility = Visibility.Collapsed;
        visibleFrom = 0;
        visibleTo = 1;
        line.OpacityMask = null;
        line.Opacity = 1;
        if (text is not null)
            lineTransition.Show(text, immediate: true);
        RefreshKaraoke();
    }

    private void SetSurfaceSize(Size size)
    {
        surface.Width = size.Width;
        surface.Height = size.Height;
    }

    private (int X, int Y) GarlandPadding()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return ((int)Math.Round(garlandBleed * dpi.DpiScaleX), (int)Math.Round(garlandBleed * dpi.DpiScaleY));
    }

    public bool TryGetBounds(out ScreenRectangle bounds)
    {
        if (!DesktopPlacement.TryGetBounds(handle, out bounds))
            return false;
        var (x, y) = GarlandPadding();
        bounds.Left += x;
        bounds.Right -= x;
        bounds.Top += y;
        bounds.Bottom -= y;
        return true;
    }

    private void MoveCapsule(ScreenPoint position)
    {
        var (x, y) = GarlandPadding();
        DesktopPlacement.Move(handle, new ScreenPoint(position.X - x, position.Y - y));
    }

    public void Dismiss(bool animate = false)
    {
        if (closed)
            return;
        StopFlight();
        var duration = animate ? IslandMotion.Duration(this, 255) : TimeSpan.Zero;
        if (duration == TimeSpan.Zero || !IsVisible)
        {
            Close();
            return;
        }
        AnimateSurface(0, duration, Close);
    }

    public void HideLine(bool animate)
    {
        if (!IsVisible || (hiding && animate))
            return;
        StopFlight();
        hiding = true;
        AnimateSurface(0, animate ? IslandMotion.Duration(this, 255) : TimeSpan.Zero, () =>
        {
            if (!closed)
            {
                Hide();
                FinishWipe();
            }
            hiding = false;
        });
    }

    private double MaxWidthFor(ScreenRectangle area, double scale) =>
        Math.Clamp((area.Width - 12) / scale - 2 * garlandBleed, 116, 460);

    private (int Width, int Height, double Scale) MeasureAtCursor(string text, ScreenRectangle area, ScreenPoint cursor)
    {
        double scale = DesktopPlacement.GetMonitorScale(cursor, VisualTreeHelper.GetDpi(this).DpiScaleX);
        var size = MeasureContent(text, MaxWidthFor(area, scale));
        return ((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), scale);
    }

    private Size MeasureContent(string text, double maxWidth)
    {
        double horizontalPadding = contents.Margin.Left + contents.Margin.Right;
        double verticalPadding = contents.Margin.Top + contents.Margin.Bottom;
        var measure = new TextBlock
        {
            Text = text,
            FontFamily = line.FontFamily,
            FontSize = line.FontSize,
            LineHeight = line.LineHeight,
            LineStackingStrategy = line.LineStackingStrategy,
            MaxHeight = line.MaxHeight,
            TextWrapping = line.TextWrapping,
            TextTrimming = line.TextTrimming
        };
        double contentHeight = MaxHeight - 2 * garlandBleed;
        measure.Measure(new Size(maxWidth - horizontalPadding, contentHeight - verticalPadding));
        double previewWidth = 0;
        double previewHeight = 0;
        if (PreviewText is { Length: > 0 } preview)
        {
            var previewMeasure = new TextBlock { Text = preview, FontFamily = line.FontFamily, FontSize = nextLine.FontSize };
            previewMeasure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            previewWidth = Math.Min(280, previewMeasure.DesiredSize.Width);
            previewHeight = PreviewHeight;
        }
        double width = Math.Clamp(Math.Ceiling(Math.Max(measure.DesiredSize.Width, previewWidth)) + horizontalPadding + 1,
            116, maxWidth);
        double height = Math.Min(Math.Ceiling(measure.DesiredSize.Height) + verticalPadding + previewHeight, contentHeight);
        return new Size(width, height);
    }

    private void Present(string text, ScreenRectangle area, double? targetScale = null)
    {
        double availableWidth = MaxWidthFor(area, targetScale ?? VisualTreeHelper.GetDpi(this).DpiScaleX) + 2 * garlandBleed;
        bool areaChanged = MaxWidth != availableWidth;
        MaxWidth = availableWidth;
        if (!IsVisible)
        {
            lineTransition.Show(text, immediate: true);
            UpdatePreviewLayout(text);
            capsuleRoot.Opacity = 0;
            Show();
            UpdateLayout();
            AnimateSurface(1, IslandMotion.Duration(this, 280));
        }
        else
        {
            if (text != (wipeTarget ?? line.Text))
            {
                var duration = IslandMotion.Duration(this, 340);
                if (duration > TimeSpan.Zero)
                    BeginLineChange(text, duration, moves: false);
                else
                {
                    StopFlight();
                    FinishWipe();
                    lineTransition.Show(text, immediate: true);
                    UpdatePreviewLayout(text);
                }
            }
            else if (wipeTarget is null && (areaChanged || nextLine.Text != (PreviewText ?? "")))
            {
                UpdatePreviewLayout(text);
            }
            if (hiding)
            {
                hiding = false;
                AnimateSurface(1, IslandMotion.Duration(this, 230));
            }
        }
    }

    private void AnimateSurface(double opacity, TimeSpan duration, Action? completed = null)
    {
        StopFade();
        if (duration == TimeSpan.Zero || capsuleRoot.Opacity == opacity)
        {
            capsuleRoot.Opacity = opacity;
            completed?.Invoke();
            return;
        }

        fadeDuration = TimeSpan.FromMilliseconds(Math.Max(310, duration.TotalMilliseconds));
        fadeFrom = capsuleRoot.Opacity;
        fadeTo = opacity;
        fadeCompleted = completed;
        island.MotionFrames.Subscribe(AdvanceFade);
    }

    private void AdvanceFade(TimeSpan now)
    {
        if (fadeDuration == TimeSpan.Zero)
            return;
        if (lastFadeFrame is { } previous)
        {
            // A stalled compositor should extend the fade instead of skipping straight to its end.
            fadeElapsed += TimeSpan.FromMilliseconds(Math.Clamp((now - previous).TotalMilliseconds, 0, 18));
        }
        lastFadeFrame = now;
        double progress = fadeElapsed / fadeDuration;
        capsuleRoot.Opacity = fadeFrom + (fadeTo - fadeFrom) * IslandMotion.SmoothStep(progress);
        if (progress < 1)
            return;
        var completed = fadeCompleted;
        StopFade();
        completed?.Invoke();
    }

    private void StopFade()
    {
        if (fadeDuration > TimeSpan.Zero)
            island.MotionFrames.Unsubscribe(AdvanceFade);
        fadeDuration = fadeElapsed = TimeSpan.Zero;
        lastFadeFrame = null;
        fadeCompleted = null;
    }

    private void SpringIn(double strength, TimeSpan duration, double startingScale)
    {
        if (duration == TimeSpan.Zero)
            return;
        surfaceScale.ScaleX = surfaceScale.ScaleY = 1;
        var motion = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
        motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(startingScale, KeyTime.FromPercent(0)));
        motion.KeyFrames.Add(new EasingDoubleKeyFrame(1 + .034 * strength, KeyTime.FromPercent(.48),
            new SineEase { EasingMode = EasingMode.EaseOut }));
        motion.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1),
            new SineEase { EasingMode = EasingMode.EaseInOut }));
        surfaceScale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
        surfaceScale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
    }

    internal static ScreenPoint FindOpenPosition(ScreenRectangle area, int width, int height,
        IReadOnlyList<ScreenRectangle> occupied, (ScreenPoint Point, int MaxDistance)? nearCursor = null)
    {
        const int margin = 14;
        const int cursorGap = 32;
        const int randomAttempts = 28;
        int minX = area.Left + Math.Min(margin, Math.Max(0, (area.Width - width) / 2));
        int minY = area.Top + Math.Min(margin, Math.Max(0, (area.Height - height) / 2));
        int maxX = Math.Max(minX, area.Right - width - margin);
        int maxY = Math.Max(minY, area.Bottom - height - margin);
        var best = new ScreenPoint(minX, minY);
        long bestCost = long.MaxValue;
        double bestDistancePenalty = double.PositiveInfinity;
        int attempts = nearCursor is null ? randomAttempts : randomAttempts + 8;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            ScreenPoint candidate;
            double distancePenalty = 0;
            if (nearCursor is { } cursor)
            {
                // Check all cardinal directions as well, in case the cursor is beside a screen edge.
                int fallback = attempt - randomAttempts;
                double angle = fallback < 0 ? Random.Shared.NextDouble() * Math.Tau : fallback % 4 * Math.PI / 2;
                int radius = fallback < 0 ? Random.Shared.Next(cursorGap + 1, cursor.MaxDistance)
                    : fallback < 4 ? (cursorGap + cursor.MaxDistance) / 2 : cursorGap + 1;
                int dx = (int)Math.Round(radius * Math.Cos(angle));
                int dy = (int)Math.Round(radius * Math.Sin(angle));
                int x = cursor.Point.X + dx - (dx < 0 ? width : dx == 0 ? width / 2 : 0);
                int y = cursor.Point.Y + dy - (dy < 0 ? height : dy == 0 ? height / 2 : 0);
                candidate = new ScreenPoint(Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
                int gapX = cursor.Point.X - Math.Clamp(cursor.Point.X, candidate.X, candidate.X + width);
                int gapY = cursor.Point.Y - Math.Clamp(cursor.Point.Y, candidate.Y, candidate.Y + height);
                double distance = Math.Sqrt((double)gapX * gapX + (double)gapY * gapY);
                distancePenalty = Math.Max(0, Math.Max(cursorGap - distance, distance - cursor.MaxDistance));
            }
            else
            {
                candidate = new ScreenPoint(Random.Shared.Next(minX, maxX + 1), Random.Shared.Next(minY, maxY + 1));
            }

            long cost = occupied.Sum(other =>
                (long)Math.Max(0, Math.Min(candidate.X + width + margin, other.Right) - Math.Max(candidate.X - margin, other.Left)) *
                Math.Max(0, Math.Min(candidate.Y + height + margin, other.Bottom) - Math.Max(candidate.Y - margin, other.Top)));
            if (cost == 0 && distancePenalty == 0)
                return candidate;
            if (distancePenalty < bestDistancePenalty || (distancePenalty == bestDistancePenalty && cost < bestCost))
            {
                best = candidate;
                bestCost = cost;
                bestDistancePenalty = distancePenalty;
            }
        }
        return best;
    }

    public void Position(ScreenRectangle source, ScreenRectangle area, bool centerInArea = false)
    {
        attachment = (source, area, centerInArea);
        if (!IsVisible || !TryGetBounds(out var own))
            return;
        int y = source.Bottom + 7;
        if (y + own.Height > area.Bottom - 5)
            y = source.Top - own.Height - 7;
        var preferred = centerInArea
            ? new ScreenPoint(area.Left + (area.Width - own.Width) / 2, area.Top + (area.Height - own.Height) / 2)
            : new ScreenPoint(source.Left + (source.Width - own.Width) / 2, y);
        var point = area.KeepInside(preferred, own);
        if (point.X != own.Left || point.Y != own.Top)
            MoveCapsule(point);
    }
}
