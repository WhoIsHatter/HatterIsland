using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Windows.UI.Notifications.Management;

namespace Island;

public partial class MainWindow : Window
{
    private const double AnchorX = 520;
    private const double AnchorY = 180;
    private const double CompactHeight = 34;
    private const double SurfaceMaxWidth = 500;
    private const double PlayerMaxWidth = 398;
    private const double SurfaceMaxHeight = 204;
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly DependencyProperty MorphProgressProperty = DependencyProperty.Register(
        "MorphProgress", typeof(double), typeof(MainWindow),
        new PropertyMetadata(1d, (element, change) => ((MainWindow)element).RenderMorph((double)change.NewValue)));

    private readonly record struct CapsuleShape(double Width, double Height, double Left, double Top, double Radius, double Open, double Notice, double Tools);
    private sealed record Shortcut(string Id, string Label);
    private static readonly Shortcut[] ToolShortcuts =
    [
        new("search", "Все"), new("clipboard", "Буфер"), new("notes", "Заметки"), new("timer", "Таймер"),
        new("screen", "Экран"), new("lyrics", "Текст песни"), new("weather", "Погода"), new("system", "Система")
    ];

    private readonly DispatcherTimer clockTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer mediaTimer = new() { Interval = TimeSpan.FromMilliseconds(1000) };
    private readonly DispatcherTimer karaokeTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(32) };
    private readonly DispatcherTimer hoverTimer = new(DispatcherPriority.Normal);
    private readonly DispatcherTimer hoverPoll = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(24) };
    private readonly Rectangle[] bars;
    private IslandSettings settings = IslandSettings.Load();
    private GlobalSystemMediaTransportControlsSessionManager? mediaManager;
    private GlobalSystemMediaTransportControlsSession? mediaSession;
    private readonly RecentPlayback<GlobalSystemMediaTransportControlsSession> recentPlayback = new();
    private (string Source, string Title, string Artist)? coverKey;
    private long coverRequest;
    private long nextCoverRead;
    private string? coverFingerprint;
    private readonly MusicBeat musicBeat = new();
    private MusicPulse musicPulse;
    private long lastMusicAccent;
    private double lastAccentStrength;
    private long artworkVersion;
    private (Color Primary, Color Secondary)? coverColors;
    private string mediaAlbum = "";
    private IntPtr windowHandle;
    private ScreenPoint anchor;
    private Point visualAnchor;
    private CapsuleShape currentShape;
    private CapsuleShape morphFrom;
    private CapsuleShape morphTo;
    private long morphVersion;
    private bool refitAfterHoverMorph;
    private double compactOpacityFrom;
    private double playerOpacityFrom;
    private ScreenPoint? hoverPin;
    private bool hoverTarget;
    private (Point Cursor, ScreenPoint Anchor)? dragStart;
    private (int HalfWidth, int Height) dragSize;
    private Point? lastDragCursor;
    private ScreenPoint snapTarget;
    private Point followTarget;
    private Vector movementVelocity;
    private TimeSpan? lastMovementFrame;
    private double dockElapsed;
    private bool renderingMovement;
    internal MotionFrameClock MotionFrames { get; } = new();
    internal bool FullscreenEffectsReduced { get; private set; }
    private bool fullscreenForeground;
    private IntPtr minecraftForeground;
    internal bool MinecraftOverlayActive => settings.MinecraftOverlay && minecraftForeground != IntPtr.Zero;
    private bool docking;
    private SnapGridWindow? snapWindow;
    private SettingsSite? settingsSite;
    private readonly IslandToolsState tools = new();
    private IslandToolsWindow? toolsWindow;
    private bool toolsOpen;
    private bool mixerOpen;
    private FileSystemWatcher? downloadsWatcher;
    private DateTimeOffset lastDownloadNotice;
    private readonly LyricsLookup lyrics = new();
    private readonly LyricLineTransition compactLyricsTransition;
    private readonly LyricLineTransition inlineLyricsTransition;
    private readonly LyricLineTransition nightLyricsTransition;
    private readonly KaraokeHighlight compactKaraoke;
    private readonly KaraokeHighlight inlineKaraoke;
    private readonly KaraokeHighlight nightKaraoke;
    private ToolLookups.SongLine? inlineKaraokeCue;
    private ToolLookups.SongLine? nightKaraokeCue;
    private TimeSpan lyricsPosition;
    private LyricsCapsule? floatingLyrics;
    private PuppetLyrics? puppetLyrics;
    private readonly Queue<LyricsCapsule> scatteredLyrics = new();
    private LyricsLookup.Track? scatterTrack;
    private ScreenRectangle scatterArea;
    private ToolLookups.SongLine? lastScatteredLine;
    private DateTimeOffset noticeUntil;
    private readonly WindowsNotificationFeed notifications;
    private readonly NotificationSound notificationSound = new();
    private readonly WindowsBannerSuppression banners = new();
    private readonly Queue<IslandNotification> pendingNotifications = new();
    private string? deferredToolNotice;
    private bool requestingNotifications;
    private bool notificationActive;
    private (int Percent, bool Charging)? battery;
    private DateTime nextBatteryRead;
    private bool moved;
    private bool expanded;
    private bool playing;
    private TimeSpan mediaPosition;
    private TimeSpan? mediaDuration;
    private DateTimeOffset mediaPositionUpdated;
    private double mediaRate = 1;
    private bool hasTrack;
    private bool readingMedia;
    private bool closed;

    public MainWindow()
    {
        InitializeComponent();
        MusicWaves.GarlandShareChanged += CapsuleDecoration.SetGarlandContourShare;
        musicBeat.Changed += pulse =>
        {
            musicPulse = pulse;
            if (pulse.Accent > 0)
            {
                CapsuleDecoration.ReactToBass(pulse.Accent);
                floatingLyrics?.ReactToBass(pulse.Accent);
                foreach (var capsule in scatteredLyrics)
                    capsule.ReactToBass(pulse.Accent);
                lastMusicAccent = Stopwatch.GetTimestamp();
                lastAccentStrength = pulse.Accent;
                if (settings.ContourSparks)
                    MusicWaves.StartSpark(pulse.Accent);
            }
            ApplyMusicPulse();
            puppetLyrics?.ReactToMusic(pulse);
        };
        compactKaraoke = new(CompactLyric, () => LyricTrackTint);
        inlineKaraoke = new(InlineLyric, () => LyricTrackTint);
        nightKaraoke = new(NightLyric, () => LyricTrackTint);
        compactLyricsTransition = new(CompactLyric, () => OnInlineLyricChanged(compactKaraoke, whenExpanded: false));
        inlineLyricsTransition = new(InlineLyric, () => OnInlineLyricChanged(inlineKaraoke, whenExpanded: true));
        nightLyricsTransition = new(NightLyric, OnNightLyricChanged);
        notifications = new(Dispatcher, QueueNotification, StopNotifications);
        bars = [Bar1, Bar2, Bar3, Bar4];
        Opacity = 0;
        ApplyOptions();

        clockTimer.Tick += (_, _) => { UpdateFullscreenEffects(); UpdateClock(); UpdateToolsClock(); };
        tools.Completed += NotifyTool;
        tools.TimerCompleted += () =>
        {
            if (toolsOpen)
                toolsWindow?.ShowStatus("Таймер завершён");
            if (settings.PlayTimerSound)
                notificationSound.Play(settings.NotificationVolume, timer: true);
        };
        mediaTimer.Tick += async (_, _) => await UpdateMediaAsync();
        karaokeTimer.Tick += (_, _) => UpdateLyricsViews();
        hoverTimer.Tick += (_, _) => CommitHover();
        hoverPoll.Tick += (_, _) =>
        {
            CheckHover();
            puppetLyrics?.UpdateDragTarget();
        };
        SourceInitialized += (_, _) =>
        {
            var helper = new WindowInteropHelper(this);
            windowHandle = helper.Handle;
            DesktopPlacement.ConfigureToolWindow(windowHandle);
            DesktopPlacement.ConfigureOwner(windowHandle);
            HwndSource.FromHwnd(windowHandle)?.AddHook(HandleWindowMessage);
            DesktopPlacement.AddClipboardFormatListener(windowHandle);
            if (!DesktopPlacement.SetPanelHotkey(windowHandle, tools.State.Hotkey))
                tools.Update(tools.State with { Hotkey = false });
            DesktopPlacement.SetPuppetPlacementResetHotkey(windowHandle, true);
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (closed)
                return;
            MovePosition(visualAnchor, force: true);
            SetExpanded(expanded, immediate: true);
            if (dragStart is not null)
            {
                dragSize = CompactSize();
                lastDragCursor = null;
            }
        }, DispatcherPriority.Loaded);
        ContentRendered += StartIsland;
        IsVisibleChanged += (_, _) =>
        {
            UpdateMusicContour();
            if (IsVisible && !closed)
            {
                hoverPoll.Start();
            }
            else
            {
                hoverPoll.Stop();
                hoverTimer.Stop();
                if (mixerOpen)
                    SetMixerView(false);
                floatingLyrics?.HideLine(animate: false);
                puppetLyrics?.Retract(animate: false);
                foreach (var capsule in scatteredLyrics)
                    capsule.PauseScatter(animate: false);
            }
        };
        Deactivated += (_, _) =>
        {
            if (toolsOpen && settings.PanelAutoClose && toolsWindow?.SelectingScreen == false)
                CloseTools();
        };
    }

    private async void StartIsland(object? sender, EventArgs e)
    {
        ContentRendered -= StartIsland;
        ScreenPoint? position = settings.AnchorPosition;
        if (position is null && settings.Position is { } legacy)
        {
            double oldWidth = 42 + (settings.ShowClock ? settings.ShowSeconds ? 128 : 85 : 0)
                + (settings.ShowMedia ? 218 : 0) + (settings.ShowClock && settings.ShowMedia ? 23 : 0);
            var dpi = VisualTreeHelper.GetDpi(this);
            position = new ScreenPoint(legacy.X + Pixels(oldWidth / 2, dpi.DpiScaleX),
                legacy.Y + Pixels(7, dpi.DpiScaleY));
        }
        PlaceIsland(position);
        Opacity = 1;
        UpdateFullscreenEffects();
        ConfigureWaves(IsLoaded && MotionEnabled);
        ConfigureCharacter();
        UpdateMusicContour();
        UpdateToolsClock();
        if (tools.State.DownloadAlerts)
            SetDownloadAlerts(true);
        clockTimer.Start();
        mediaTimer.Start();
        settingsSite = SettingsSite.Start(Dispatcher, () => settings, ApplySiteOptions);
        SettingsOption.IsEnabled = settingsSite is not null;
        if (settings.ShowWindowsNotifications)
            await StartNotificationsAsync(ask: false);
        await UpdateMediaAsync();
    }

    private void ApplyOptions()
    {
        int motionSpeed = settings.Animate ? settings.AnimationSpeed : 0;
        IslandMotion.SetSpeed(this, motionSpeed);
        IslandMotion.SetSpeed(SettingsMenu, motionSpeed);
        if (!MotionEnabled)
        {
            PlayerArt.BeginAnimation(OpacityProperty, null);
            Progress.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        }
        IslandPalette.Apply(Resources, settings);
        IslandPalette.Apply(SettingsMenu.Resources, settings);
        CapsuleDecoration.Apply(settings, MotionFrames, FullscreenEffectsReduced);
        PlayerWinterTree.Visibility = VisibleWhen(settings.SeasonalStyle == "winter" &&
            settings.ActiveSeasonProfile.WinterTreeEnabled);
        CapsuleSkin.Background = CapsuleDecoration.TintBackground((Brush)Resources["IslandFill"]);
        UpdatePlayerPalette(TimeSpan.Zero);
        MusicWaves.Opacity = Character.Opacity = settings.IslandOpacity / 100d;
        Capsule.Opacity = Mix(settings.IslandOpacity, settings.PanelOpacity, currentShape.Tools) / 100d;
        ApplyShadow();
        var shortcuts = settings.QuickTools.Where(settings.IsToolVisible)
            .Select(id => ToolShortcuts.First(tool => tool.Id == id)).Append(new Shortcut("mixer", "Микшер")).ToArray();
        QuickLinks.ItemsSource = shortcuts;
        ToolsOption.Visibility = VisibleWhen(IslandSettings.ToolIds.Any(settings.IsToolVisible));
        IslandScale.ScaleX = IslandScale.ScaleY = SizeFactor;
        if (toolsOpen && toolsWindow is { } panel)
        {
            panel.ApplySettings(settings);
            UpdateToolsScale(panel);
        }
        ClockOption.IsChecked = settings.ShowClock;
        SecondsOption.IsChecked = settings.ShowSeconds;
        MediaOption.IsChecked = settings.ShowMedia;
        WindowsNotificationsOption.IsChecked = notifications.Enabled;
        if (IsLoaded)
            banners.Apply(notifications.Enabled && settings.SuppressWindowsBanners);
        if (settings.NotificationVolume == 0 || (!settings.PlayNotificationSound && !settings.PlayTimerSound))
            notificationSound.Dispose();
        if (!settings.ShowNotificationBody)
            NoticeBody.Text = "";
        NoticeBody.Visibility = VisibleWhen(NoticeBody.Text.Length > 0);
        TopmostOption.IsChecked = settings.AlwaysOnTop;
        ClockText.Visibility = PlayerClock.Visibility = VisibleWhen(settings.ShowClock);
        ExpandedMedia.Visibility = Wave.Visibility = VisibleWhen(settings.ShowMedia);
        ExpandedClock.Visibility = VisibleWhen(settings.ShowClock && !settings.ShowMedia);
        SecondsOption.IsEnabled = settings.ShowClock;
        Topmost = settings.AlwaysOnTop || MinecraftOverlayActive;
        nextBatteryRead = DateTime.MinValue;
        UpdateClock();
        UpdateCompactMedia();
        UpdateWave();
        ConfigureWaves(IsLoaded && MotionEnabled);
        ConfigureCharacter();
        UpdateMusicContour();
        floatingLyrics?.ApplySettings(settings);
        puppetLyrics?.ApplySettings(settings);
        foreach (var capsule in scatteredLyrics)
            capsule.ApplySettings(settings);
        UpdateLyricsViews();
    }

    private static Visibility VisibleWhen(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateClock()
    {
        DateTime now = DateTime.Now;
        string format = settings.Clock12Hour
            ? (settings.ShowSeconds ? "h:mm:ss tt" : "h:mm tt")
            : (settings.ShowSeconds ? "HH:mm:ss" : "HH:mm");
        string time = now.ToString(format, CultureInfo.InvariantCulture);
        if (ClockText.Text != time)
            ClockText.Text = PlayerClock.Text = LargeClock.Text = time;
        string date = now.ToString("dddd, d MMMM", Russian);
        if (DateText.Text != date)
        {
            DateText.Text = date;
            CompactDate.Text = now.ToString("d MMM", Russian);
        }
        if (settings.ShowBattery && now >= nextBatteryRead)
        {
            nextBatteryRead = now.AddSeconds(15);
            var updated = DesktopPlacement.ReadBattery();
            if (updated != battery)
            {
                battery = updated;
                if (currentShape.Width > 0 && dragStart is null && !docking)
                    SetExpanded(expanded);
            }
        }
        DateText.Visibility = VisibleWhen(settings.ShowDate);
        bool hasBattery = settings.ShowBattery && battery is not null;
        BatteryText.Visibility = VisibleWhen(hasBattery);
        CompactDate.Visibility = VisibleWhen(settings.ShowDate && !NightModeActive);
        CompactBattery.Visibility = VisibleWhen(hasBattery && !NightModeActive);
        ExtraInfo.Visibility = VisibleWhen(settings.ShowDate || hasBattery);
        ExtraInfo.Margin = new Thickness(0, settings.ShowMedia || settings.ShowClock ? 5 : 11, 0, 0);
        double compactInset = settings.ShowClock || settings.ShowMedia ? 9 : 0;
        CompactDate.Margin = new Thickness(compactInset, 0, 0, 0);
        CompactBattery.Margin = new Thickness(settings.ShowDate ? 9 : compactInset, 0, 0, 0);
        BatteryText.Margin = new Thickness(settings.ShowDate ? 14 : 0, 0, 0, 0);
        if (battery is { } power)
        {
            CompactBattery.Text = $"{power.Percent}%";
            BatteryText.Text = power.Charging ? $"{power.Percent}% · зарядка" : $"{power.Percent}% · батарея";
        }
        EmptyLabel.Visibility = VisibleWhen(!settings.ShowClock && !settings.ShowMedia && !settings.ShowDate && !hasBattery);
    }

    private IntPtr HandleWindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0021 && !toolsOpen)
        {
            handled = true;
            return new IntPtr(3); // MA_NOACTIVATE leaves the mouse event in the queue.
        }
        if (message == 0x031D && tools.TrackClipboard)
            Dispatcher.BeginInvoke(() =>
            {
                int count = tools.ClipboardHistory.Count;
                string? previous = tools.ClipboardHistory.FirstOrDefault();
                tools.ReadClipboard();
                if (count != tools.ClipboardHistory.Count || previous != tools.ClipboardHistory.FirstOrDefault())
                    NotifyTool("Скопировано");
            });
        if (message == 0x0312)
        {
            if (wParam == new IntPtr(DesktopPlacement.PanelHotkeyId))
                Dispatcher.BeginInvoke(() => ShowTools(focusSearch: true));
            else if (wParam == new IntPtr(DesktopPlacement.PuppetPlacementResetHotkeyId))
                Dispatcher.BeginInvoke(() =>
                {
                    if (settings.LyricsDisplay != "puppet")
                        return;
                    puppetLyrics?.ResetPlacement();
                    NotifyTool("Расположение строк сброшено");
                });
        }
        return IntPtr.Zero;
    }

    private void MenuOpened(object sender, RoutedEventArgs e)
    {
        if (PresentationSource.FromVisual(SettingsMenu) is HwndSource popup)
            DesktopPlacement.ConfigureToolWindow(popup.Handle);
        CheckHover();
    }

    private void HoverChanged(object sender, RoutedEventArgs e) => CheckHover();

    private void CheckHover()
    {
        if (!CanHover || !DesktopPlacement.TryGetPointer(out var pointer))
        {
            hoverTimer.Stop();
            return;
        }

        bool hover = IsHovering(pointer);
        if (hover == expanded)
        {
            hoverTimer.Stop();
            return;
        }
        if (hoverTimer.IsEnabled && hover == hoverTarget)
            return;

        hoverTarget = hover;
        int delay = hover ? settings.HoverDelay : settings.CollapseDelay;
        if (delay == 0)
        {
            CommitHover();
            return;
        }
        hoverTimer.Interval = TimeSpan.FromMilliseconds(delay);
        hoverTimer.Start();
    }

    private bool CanHover => !closed && IsVisible && Opacity > 0 && !toolsOpen && !ShowingWindowsNotice &&
        dragStart is null && !docking && !SettingsMenu.IsOpen && !MixerControls.IsMouseCaptureWithin;

    private bool IsHovering(ScreenPoint pointer) =>
        (CurrentCapsuleBounds().Contains(pointer) && (Capsule.IsMouseOver || DesktopPlacement.IsWindowAt(windowHandle, pointer))) ||
        (expanded && currentShape != morphTo && CapsuleBounds(morphTo).Contains(pointer));

    private void CommitHover()
    {
        hoverTimer.Stop();
        if (!CanHover || !DesktopPlacement.TryGetPointer(out var pointer))
            return;
        bool hover = IsHovering(pointer);
        if (hover == expanded || hover != hoverTarget)
            return;
        hoverPin = hover ? pointer : null;
        SetExpanded(hover);
    }

    private bool ShowingWindowsNotice => notificationActive;
    private Size CompactDimensions()
    {
        if (ShowingWindowsNotice)
            return MeasureSurface(WindowsNoticeContent, WindowsNotice.Padding, new Size(234, 51));
        if (ToolNotice.Visibility == Visibility.Visible)
            return MeasureSurface(ToolNotice, ToolNoticeViewport.Padding, new Size(132, CompactHeight));
        return MeasureSurface(CompactSummary, CompactNormalViewport.Padding, new Size(86, CompactHeight));
    }

    private Size MeasureSurface(FrameworkElement content, Thickness padding, Size minimum, double widthLimit = SurfaceMaxWidth)
    {
        var area = DesktopPlacement.GetNearestWorkArea(anchor);
        var dpi = VisualTreeHelper.GetDpi(this);
        double maxWidth = Math.Clamp((area.Width - 12) / (dpi.DpiScaleX * SizeFactor), 1, widthLimit);
        double maxHeight = Math.Clamp((area.Height - 12) / (dpi.DpiScaleY * SizeFactor), 1, SurfaceMaxHeight);
        double horizontal = padding.Left + padding.Right;
        double vertical = padding.Top + padding.Bottom;

        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = Math.Min(maxWidth, Math.Max(minimum.Width, Math.Ceiling(content.DesiredSize.Width) + horizontal + 1));
        content.Measure(new Size(Math.Max(1, width - horizontal), double.PositiveInfinity));
        double height = Math.Min(maxHeight, Math.Max(minimum.Height, Math.Ceiling(content.DesiredSize.Height) + vertical + 1));
        return new Size(width, height);
    }
    private bool MotionEnabled => settings.Animate && SystemParameters.ClientAreaAnimation;
    private double SizeFactor => settings.IslandSize / 100d;
    private double Duration(double milliseconds) => milliseconds * 100 / settings.AnimationSpeed;

    private void SetExpanded(bool show, bool immediate = false)
    {
        show &= !ShowingWindowsNotice && !toolsOpen;
        show &= settings.ShowMedia || settings.ShowClock || settings.ShowDate || (settings.ShowBattery && battery is not null);
        if (!show && mixerOpen)
            SetMixerView(false);
        expanded = show;
        if (!show)
            hoverPin = null;
        double openMinimum = settings.ShowMedia ? 306 : 270;
        if (show && morphTo.Open == 1)
            openMinimum = Math.Max(openMinimum, morphTo.Width);
        var dimensions = toolsOpen ? ToolsDimensions() : show
            ? MeasureSurface(ExpandedContent, Expanded.Padding, new Size(openMinimum, CompactHeight),
                settings.ShowMedia ? PlayerMaxWidth : SurfaceMaxWidth)
            : CompactDimensions();
        double width = dimensions.Width;
        double height = dimensions.Height;
        double left = AnchorX - width / 2;
        double top = AnchorY;

        if (windowHandle != IntPtr.Zero && (toolsOpen || show || ShowingWindowsNotice || (dragStart is null && !docking)))
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var area = DesktopPlacement.GetNearestWorkArea(anchor);
            double scaleX = dpi.DpiScaleX * SizeFactor;
            double minLeft = AnchorX + (area.Left + 6 - anchor.X) / scaleX;
            double maxLeft = AnchorX + (area.Right - 6 - anchor.X) / scaleX - width;
            double scaleY = dpi.DpiScaleY * SizeFactor;
            double minTop = AnchorY + (area.Top + 6 - anchor.Y) / scaleY;
            double maxTop = AnchorY + (area.Bottom - 6 - anchor.Y) / scaleY - height;
            if (anchor.Y + height * scaleY > area.Bottom - 6)
                top += CompactHeight - height;
            if (show && hoverPin is { } pointer)
            {
                double pointerX = AnchorX + (pointer.X - anchor.X) / scaleX;
                double pointerY = AnchorY + (pointer.Y - anchor.Y) / scaleY;
                left = KeepUnderPointer(left, width, pointerX);
                top = KeepUnderPointer(top, height, pointerY);
            }
            if (minLeft <= maxLeft)
                left = Math.Clamp(left, minLeft, maxLeft);
            top = Math.Clamp(top, minTop, Math.Max(minTop, maxTop));
        }

        double radius = toolsOpen ? settings.PanelRadius :
            (show ? 26 : ShowingWindowsNotice ? 20 : CompactHeight / 2) * settings.CornerRoundness / 100;
        var target = new CapsuleShape(width, height, left, top, radius, show ? 1 : 0,
            ShowingWindowsNotice && !toolsOpen ? 1 : 0, toolsOpen ? 1 : 0);
        if (!immediate && morphTo == target)
            return;

        // Keep the hover transition on its original timing when a clock, title or timer changes mid-flight.
        if (!immediate && currentShape.Open != morphTo.Open &&
            target.Open == morphTo.Open && target.Notice == morphTo.Notice && target.Tools == morphTo.Tools)
        {
            refitAfterHoverMorph = true;
            return;
        }

        refitAfterHoverMorph = false;
        var start = currentShape;
        long version = ++morphVersion;
        compactOpacityFrom = Compact.Opacity;
        playerOpacityFrom = Expanded.Opacity;
        UpdateContentViewport(target);
        morphTo = target;
        morphFrom = immediate || !MotionEnabled || start.Width == 0 ? target : start;
        if (morphFrom == target)
        {
            BeginAnimation(MorphProgressProperty, null);
            CompleteMorph(version);
            return;
        }

        ReserveSurface(start, target);
        double openChange = Math.Abs(target.Open - start.Open);
        double toolsChange = Math.Abs(target.Tools - start.Tools);
        double noticeChange = Math.Abs(target.Notice - start.Notice);
        double milliseconds = toolsChange > 0 ? (toolsOpen ? 510 : 430) * Math.Max(.52, toolsChange)
            : noticeChange > 0 ? 430 * Math.Max(.52, noticeChange)
            : openChange > 0 ? (IsHoverClosing ? 520 : 460) * Math.Max(.52, openChange) : 245;
        var duration = TimeSpan.FromMilliseconds(Duration(milliseconds));
        var animation = IsHoverClosing
            ? new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.Stop }
            : IslandMotion.Ease(0, 1, duration, bothEnds: true);
        animation.Completed += (_, _) => CompleteMorph(version);
        BeginAnimation(MorphProgressProperty, animation);
    }

    private static double KeepUnderPointer(double start, double length, double pointer)
    {
        double inset = Math.Min(8, length / 2);
        return Math.Clamp(start, pointer - length + inset, pointer - inset);
    }

    private void UpdateContentViewport(CapsuleShape target)
    {
        if (target.Open == 1)
        {
            Expanded.Width = target.Width;
            Expanded.Height = target.Height;
        }
        else if (target.Tools == 0)
        {
            Compact.Width = target.Width;
        }
    }

    private bool IsHoverTransition => morphFrom.Open != morphTo.Open &&
        morphFrom.Notice == 0 && morphTo.Notice == 0 && morphFrom.Tools == 0 && morphTo.Tools == 0;

    private bool IsHoverClosing => IsHoverTransition && morphFrom.Open > morphTo.Open;

    private void CompleteMorph(long version)
    {
        if (closed || version != morphVersion)
            return;
        RenderMorph(1);
        if (!toolsOpen && currentShape.Tools == 0 && toolsWindow is not null)
            ReleaseTools();
        // Keep the opening envelope until the close and trim its trailing edges without moving the HWND.
        if (!IsHoverTransition || IsHoverClosing)
            ReserveSurface(currentShape, currentShape, keepOrigin: IsHoverClosing);
        if (expanded && !hoverTimer.IsEnabled)
            CheckHover();
        if (refitAfterHoverMorph)
        {
            refitAfterHoverMorph = false;
            SetExpanded(expanded);
        }
    }

    private void RenderMorph(double progress)
    {
        double shapeProgress = IsHoverClosing ? IslandMotion.SmoothStep((progress - .16) / .84) : progress;
        currentShape = new CapsuleShape(
            Mix(morphFrom.Width, morphTo.Width, shapeProgress),
            Mix(morphFrom.Height, morphTo.Height, shapeProgress),
            Mix(morphFrom.Left, morphTo.Left, shapeProgress),
            Mix(morphFrom.Top, morphTo.Top, shapeProgress),
            Mix(morphFrom.Radius, morphTo.Radius, shapeProgress),
            Mix(morphFrom.Open, morphTo.Open, shapeProgress),
            Mix(morphFrom.Notice, morphTo.Notice, shapeProgress),
            Mix(morphFrom.Tools, morphTo.Tools, shapeProgress));
        Capsule.Width = currentShape.Width;
        Capsule.Height = currentShape.Height;
        Canvas.SetLeft(Capsule, currentShape.Left);
        Canvas.SetTop(Capsule, currentShape.Top);
        Capsule.CornerRadius = new CornerRadius(currentShape.Radius);
        // Reveal fixed-size viewports through the changing capsule instead of rewrapping them on every frame.
        Canvas.SetLeft(Compact, (currentShape.Width - Compact.Width) / 2);
        if (!double.IsNaN(Expanded.Width))
            Canvas.SetLeft(Expanded, (currentShape.Width - Expanded.Width) / 2);
        Capsule.Opacity = Mix(settings.IslandOpacity, settings.PanelOpacity, currentShape.Tools) / 100d;
        double baseOpacity = 1 - IslandMotion.SmoothStep(currentShape.Tools / .62);
        if (IsHoverClosing)
        {
            Compact.Opacity = Mix(compactOpacityFrom, 1, IslandMotion.SmoothStep((progress - .36) / .59));
            Expanded.Opacity = Mix(playerOpacityFrom, 0, IslandMotion.SmoothStep(progress / .22));
        }
        else if (IsHoverTransition)
        {
            Compact.Opacity = Mix(compactOpacityFrom, 0, IslandMotion.SmoothStep((progress - .12) / .49));
            Expanded.Opacity = Mix(playerOpacityFrom, 1, IslandMotion.SmoothStep((progress - .22) / .62));
        }
        else
        {
            Compact.Opacity = baseOpacity * (1 - IslandMotion.SmoothStep((currentShape.Open - .12) / .49));
            Expanded.Opacity = baseOpacity * IslandMotion.SmoothStep((currentShape.Open - .22) / .62);
        }
        ExpandedOffset.Y = 7 * (1 - currentShape.Open);
        ToolsHost.Opacity = IslandMotion.SmoothStep((currentShape.Tools - .25) / .65);
        ToolsOffset.Y = 9 * (1 - currentShape.Tools);
        ToolsHost.Visibility = VisibleWhen(toolsWindow is not null);
        ToolsHost.IsHitTestVisible = toolsOpen && currentShape.Tools > .72;
        double notice = currentShape.Notice;
        CompactNormalViewport.Opacity = ToolNotice.Visibility == Visibility.Visible ? 0 : 1 - IslandMotion.SmoothStep(notice / .62);
        CompactNormalViewport.IsHitTestVisible = CompactNormalViewport.Opacity > 0;
        WindowsNotice.Opacity = IslandMotion.SmoothStep((notice - .24) / .68);
        WindowsNotice.Visibility = VisibleWhen(WindowsNotice.Opacity > 0);
        NoticeOffset.Y = 5 * (1 - WindowsNotice.Opacity);
        if (notice == 0 && !ShowingWindowsNotice)
            NoticeApp.Text = NoticeTitle.Text = NoticeBody.Text = "";
        Compact.Visibility = VisibleWhen(Compact.Opacity > 0);
        Expanded.Visibility = VisibleWhen(Expanded.Opacity > 0);
        Compact.IsHitTestVisible = currentShape.Open < 0.32;
        Expanded.IsHitTestVisible = !toolsOpen && currentShape.Open > 0.72;
        UpdateDecorations();
        PositionFloatingLyrics();
    }

    private static double Mix(double start, double end, double fraction) => start + (end - start) * fraction;

    private void UpdateFullscreenEffects()
    {
        UpdateMinecraftOverlay();
        bool wasFullscreen = fullscreenForeground;
        fullscreenForeground = (settings.OptimizeFullscreen || settings.GameLyricsZoneEnabled) &&
            (DesktopPlacement.ShouldOptimizeFullscreenForeground(anchor) ?? fullscreenForeground);
        if (wasFullscreen != fullscreenForeground && settings.GameLyricsZoneEnabled)
            UpdateLyricsViews();
        bool reduceEffects = settings.OptimizeFullscreen && fullscreenForeground;
        if (reduceEffects == FullscreenEffectsReduced)
            return;
        FullscreenEffectsReduced = reduceEffects;
        CapsuleDecoration.SetMotion(settings, reduceEffects);
        IslandMotion.ApplyRenderMode(windowHandle, reduceEffects);
        floatingLyrics?.UpdateRenderMode();
        puppetLyrics?.SetReducedDecorationMotion(reduceEffects);
        foreach (var capsule in scatteredLyrics)
            capsule.UpdateRenderMode();
        ApplyShadow();
        ConfigureWaves(IsLoaded && MotionEnabled);
        ConfigureCharacter();
        UpdateWave();
        UpdateMusicContour();
        lastDragCursor = null;
    }

    private ScreenRectangle? GameLyricArea(ScreenRectangle area)
    {
        if (!settings.GameLyricsZoneEnabled || !fullscreenForeground)
            return null;
        return new ScreenRectangle
        {
            Left = area.Left + (int)Math.Round(area.Width * settings.GameZoneX / 100d),
            Top = area.Top + (int)Math.Round(area.Height * settings.GameZoneY / 100d),
            Right = area.Left + (int)Math.Round(area.Width * (settings.GameZoneX + settings.GameZoneWidth) / 100d),
            Bottom = area.Top + (int)Math.Round(area.Height * (settings.GameZoneY + settings.GameZoneHeight) / 100d)
        };
    }

    private void UpdateMinecraftOverlay()
    {
        IntPtr previous = minecraftForeground;
        minecraftForeground = settings.MinecraftOverlay
            ? DesktopPlacement.MinecraftForeground() ?? minecraftForeground
            : IntPtr.Zero;

        if (minecraftForeground != previous)
        {
            Topmost = settings.AlwaysOnTop || MinecraftOverlayActive;
            if (floatingLyrics is not null)
                floatingLyrics.Topmost = Topmost;
            puppetLyrics?.SetTopmost(Topmost);
            foreach (var capsule in scatteredLyrics)
                capsule.Topmost = Topmost;
        }
        if (MinecraftOverlayActive)
            DesktopPlacement.KeepAbove(windowHandle, minecraftForeground);
    }

    private void ApplyShadow() =>
        CapsuleSkin.Effect = settings.ShowShadow && !FullscreenEffectsReduced ? IslandShadow : null;

    private void ConfigureWaves(bool motion) => MusicWaves.Configure(motion && settings.ShowWaves && !FullscreenEffectsReduced,
        settings.AnimationSpeed, settings.WaveHeight, CapsuleSkin.Background, (Brush)Resources["IslandWave"], MusicColors);

    private void UpdateMusicContour()
    {
        bool show = !closed && IsVisible && playing && settings.ShowMedia && settings.ShowMusicGlow &&
            settings.MusicGlowIntensity > 0;
        bool animate = MotionEnabled && IsVisible;
        var fade = !closed && IsVisible ? IslandMotion.Duration(this, show ? 440 : 360) : TimeSpan.Zero;
        MusicWaves.SetReducedMotion(FullscreenEffectsReduced);
        MusicWaves.SetMusicContour(show, animate, settings.MusicGlowIntensity / 100d, BassShape, fade);
        MusicWaves.SetContourStyle(settings.ContourTwoTone, settings.ContourBreath);
        bool lyricBeat = settings.LyricsDisplay == "puppet" ||
            settings.LyricsBeatEntrance && settings.LyricsDisplay == "scatter" && settings.LyricsScatterPlacement == "cursor";
        var season = settings.ActiveSeasonProfile;
        MusicWaves.SetGarland(settings.SeasonalStyle == "winter" && season.GarlandEnabled
            ? season.GarlandBrightness / 100d : 0, season.GarlandSpacing);
        bool seasonBeat = settings.SeasonalStyle != "none" && season.SeasonParticleBass &&
            season.SeasonParticleDensity > 0 && season.SeasonParticleOpacity > 0;
        musicBeat.SetActive(!closed && playing && settings.ShowMedia && animate &&
            (settings.LyricsDisplay == "puppet" || !FullscreenEffectsReduced &&
                ((show && (settings.MusicGlowBass || settings.ContourBreath || settings.ContourSparks)) || lyricBeat || seasonBeat)));
        if (!playing)
            lastMusicAccent = 0;
        UpdateTrackFinale();
        ApplyMusicPulse();
    }

    private void ApplyMusicPulse()
    {
        bool contour = settings.ShowMusicGlow && settings.MusicGlowIntensity > 0;
        double bass = contour && settings.MusicGlowBass ? musicPulse.Bass : 0;
        double impact = contour && settings.ContourBreath ? musicPulse.Impact : 0;
        MusicWaves.SetMusicPulse(bass, musicPulse.Quiet, impact);
        UpdateBassShape(Math.Clamp(bass + impact * .54, 0, 1));
    }

    private void UpdateBassShape(double bass)
    {
        if (!MotionEnabled || FullscreenEffectsReduced || toolsOpen || ShowingWindowsNotice ||
            ToolNotice.Visibility == Visibility.Visible || dragStart is not null || docking)
            bass = 0;
        bass *= currentShape.Open;

        var duration = FullscreenEffectsReduced || !MotionEnabled ? TimeSpan.Zero : TimeSpan.FromMilliseconds(60);
        SetBassScale(ScaleTransform.ScaleXProperty, 1 + bass * .024, duration);
        double verticalStretch = Math.Min(.15, 15 / Math.Max(1, currentShape.Height));
        SetBassScale(ScaleTransform.ScaleYProperty, 1 + bass * verticalStretch, duration);
    }

    private void SetBassScale(DependencyProperty property, double target, TimeSpan duration)
    {
        if (Math.Abs((double)BassShape.GetAnimationBaseValue(property) - target) < .001 &&
            (duration > TimeSpan.Zero || !BassShape.HasAnimatedProperties))
            return;
        double from = (double)BassShape.GetValue(property);
        BassShape.SetValue(property, target);
        BassShape.BeginAnimation(property, duration == TimeSpan.Zero ? null : IslandMotion.Ease(from, target, duration));
    }

    private void ConfigureCharacter()
    {
        Character.SetAppearance(CharacterSlot, IsLoaded && settings.ShowCharacter, MotionEnabled && !FullscreenEffectsReduced, settings,
            (Brush)Resources["IslandText"], (Brush)Resources["IslandFill"], (Brush)Resources["IslandAccent"]);
        UpdateDecorations();
    }

    private void UpdateDecorations()
    {
        var bounds = new Rect(currentShape.Left, currentShape.Top, currentShape.Width, currentShape.Height);
        bool notice = WindowsNotice.Opacity > 0 || ToolNotice.Visibility == Visibility.Visible;
        if (notice || toolsOpen || dragStart is not null || docking || currentShape.Open == 0)
            UpdateBassShape(0);
        double contourStrength = !notice ? 1 - currentShape.Tools : 0;
        double waveStrength = playing && settings.ShowMedia
            ? contourStrength * IslandMotion.SmoothStep((currentShape.Open - 0.2) / 0.8) : 0;
        double nightLight = NightModeActive ? Mix(.45, 1, currentShape.Open) : 1;
        MusicWaves.SetSurface(bounds, currentShape.Radius, waveStrength, contourStrength * nightLight, currentShape.Open);
        Character.SetPose(bounds, notice || NightModeActive ? 0 : Compact.Opacity * CompactNormalViewport.Opacity,
            playing, dragStart is not null || docking);
    }

    private void UpdateToolsClock()
    {
        var now = DateTimeOffset.Now;
        tools.Tick(now);
        var timer = tools.TimerAt(now);
        CompactTimer.Text = timer?.Label ?? "";
        CompactTimerGroup.Visibility = VisibleWhen(timer is not null);
        CompactTimerRing.Visibility = VisibleWhen(settings.ShowTimerRing);
        CompactTimerRing.ShowProgress(timer?.Progress ?? 0, timer?.Paused == true);
        CompactTimer.Opacity = timer?.Paused == true ? .65 : 1;
        UpdateLyricsViews();
        if ((ShowingWindowsNotice || ToolNotice.Visibility == Visibility.Visible) && noticeUntil <= now)
        {
            notificationActive = false;
            ToolNotice.Visibility = Visibility.Collapsed;
            UpdateDecorations();
            if (deferredToolNotice is { } message)
            {
                deferredToolNotice = null;
                NotifyTool(message);
                return;
            }
        }
        if (CanShowWindowsNotice && pendingNotifications.Count > 0)
        {
            ShowNextNotification(now);
            return;
        }
        if (dragStart is null && !docking)
            SetExpanded(expanded);
    }

    internal void NotifyTool(string text)
    {
        if (ShowingWindowsNotice)
        {
            deferredToolNotice = text;
            return;
        }
        noticeUntil = DateTimeOffset.Now.AddSeconds(3.2);
        ToolNotice.Text = text;
        ToolNotice.Visibility = Visibility.Visible;
        if (!toolsOpen && dragStart is null && !docking)
            RefitCapsule(collapse: true);
        UpdateDecorations();
    }

    private async void ToggleWindowsNotifications(object sender, RoutedEventArgs e)
    {
        if (notifications.Enabled)
        {
            notifications.Stop();
            StopNotifications();
            return;
        }
        await StartNotificationsAsync(ask: true);
    }

    private void StopNotifications()
    {
        pendingNotifications.Clear();
        if (ShowingWindowsNotice)
        {
            notificationActive = false;
            SetExpanded(false);
            UpdateDecorations();
        }
        ApplySiteOptions(settings with { ShowWindowsNotifications = false });
        if (deferredToolNotice is { } message)
        {
            deferredToolNotice = null;
            NotifyTool(message);
        }
    }

    private async Task StartNotificationsAsync(bool ask)
    {
        if (requestingNotifications)
            return;
        requestingNotifications = true;
        WindowsNotificationsOption.IsEnabled = false;
        WindowsNotificationsOption.IsChecked = false;
        try
        {
            var access = await notifications.StartAsync(ask);
            if (closed || !ask)
                return;
            if (access == UserNotificationListenerAccessStatus.Allowed)
                ApplySiteOptions(settings with { ShowWindowsNotifications = true });
            else if (access == UserNotificationListenerAccessStatus.Denied)
            {
                if (MessageBox.Show("Разреши Острову доступ к уведомлениям в параметрах конфиденциальности Windows.", "Уведомления Windows",
                    MessageBoxButton.OKCancel) == MessageBoxResult.OK)
                    Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true });
            }
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (ask && !closed)
                MessageBox.Show("Windows не смогла открыть доступ к уведомлениям.", "Уведомления Windows");
        }
        finally
        {
            requestingNotifications = false;
            if (!closed)
            {
                WindowsNotificationsOption.IsEnabled = true;
                WindowsNotificationsOption.IsChecked = notifications.Enabled;
                banners.Apply(notifications.Enabled && settings.SuppressWindowsBanners);
            }
        }
    }

    private void QueueNotification(IslandNotification notification)
    {
        pendingNotifications.Enqueue(notification);
        if (CanShowWindowsNotice)
            ShowNextNotification(DateTimeOffset.Now);
    }

    private bool CanShowWindowsNotice => !toolsOpen && currentShape.Tools == 0 &&
        !ShowingWindowsNotice && currentShape.Notice == 0 && ToolNotice.Visibility != Visibility.Visible &&
        dragStart is null && !docking && !SettingsMenu.IsOpen;

    private void ShowNextNotification(DateTimeOffset now)
    {
        var notification = pendingNotifications.Dequeue();
        NoticeApp.Text = notification.App;
        NoticeTitle.Text = notification.Title;
        NoticeBody.Text = settings.ShowNotificationBody ? notification.Body : "";
        NoticeBody.Visibility = VisibleWhen(NoticeBody.Text.Length > 0);
        noticeUntil = now.AddSeconds(settings.NotificationSeconds);
        hoverTimer.Stop();
        ToolNotice.Visibility = Visibility.Collapsed;
        notificationActive = true;
        SetExpanded(false);
        UpdateDecorations();
        if (settings.PlayNotificationSound)
            notificationSound.Play(settings.NotificationVolume);
    }

    private void RefitCapsule(bool collapse = false)
    {
        var grid = CreateGrid(DesktopPlacement.GetNearestWorkArea(anchor));
        var size = CompactSize();
        MoveAnchor(grid.Clamp(anchor, size.HalfWidth, size.Height));
        SetExpanded(!collapse && expanded);
    }

    private async Task UpdateMediaAsync()
    {
        if (readingMedia || !settings.ShowMedia || closed)
            return;

        readingMedia = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            mediaManager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(timeout.Token);
            var sessions = mediaManager.GetSessions();
            foreach (var previous in recentPlayback.Sessions.Except(sessions).ToArray())
            {
                previous.PlaybackInfoChanged -= MediaPlaybackChanged;
                recentPlayback.Remove(previous);
            }
            foreach (var candidate in sessions.Except(recentPlayback.Sessions).ToArray())
                candidate.PlaybackInfoChanged += MediaPlaybackChanged;
            foreach (var candidate in sessions)
                recentPlayback.Observe(candidate, IsMediaPlaying(candidate));
            if (!recentPlayback.Initialized)
                recentPlayback.Initialize(mediaManager.GetCurrentSession());

            var session = recentPlayback.Selected;
            var playback = session?.GetPlaybackInfo();
            var status = playback?.PlaybackStatus;
            if (session is null || status is null or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed
                or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped)
            {
                ShowMedia("Нет воспроизведения", "", null, null);
                UpdateLyricsViews();
                return;
            }

            var media = await session.TryGetMediaPropertiesAsync().AsTask(timeout.Token);
            if (closed || !settings.ShowMedia || !Equals(session, recentPlayback.Selected))
                return;
            playback = session.GetPlaybackInfo();
            status = playback?.PlaybackStatus;
            if (status is null or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed
                or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped)
            {
                ShowMedia("Нет воспроизведения", "", null, null);
                UpdateLyricsViews();
                return;
            }
            var previousKey = Equals(session, mediaSession) ? coverKey : null;
            string title = string.IsNullOrWhiteSpace(media?.Title) ? previousKey?.Title ?? "Воспроизведение" : media.Title;
            bool sameTitle = previousKey?.Title == title;
            string artist = string.IsNullOrWhiteSpace(media?.Artist) && sameTitle ? previousKey?.Artist ?? "" : media?.Artist ?? "";
            string subtitle = artist;
            if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)
                subtitle = string.IsNullOrWhiteSpace(subtitle) ? "Пауза" : $"Пауза · {subtitle}";
            var key = (session.SourceAppUserModelId, title, artist);
            string album = media?.AlbumTitle?.Trim() ?? "";
            if (album.Length == 0 && sameTitle && previousKey?.Artist == artist)
                album = mediaAlbum;
            bool coverChanged = coverKey != key || mediaAlbum != album || !Equals(session, mediaSession);
            if (coverChanged)
            {
                coverRequest++;
                nextCoverRead = 0;
                coverFingerprint = null;
                SetCover(null);
            }
            coverKey = key;
            mediaAlbum = album;
            ShowMedia(title, subtitle, session, playback);
            UpdateLyricsViews();
            if (!closed && settings.LyricsDisplay != "off" && playing && !SearchingCurrentLyrics &&
                !string.IsNullOrWhiteSpace(media?.Title) &&
                media.PlaybackType != Windows.Media.MediaPlaybackType.Video &&
                (media.PlaybackType == Windows.Media.MediaPlaybackType.Music || !string.IsNullOrWhiteSpace(media.Artist)))
                _ = SearchCurrentLyricsAsync(manual: false);
            if (Stopwatch.GetTimestamp() >= nextCoverRead)
            {
                nextCoverRead = Stopwatch.GetTimestamp() + (coverFingerprint is null ? 4 : 15) * Stopwatch.Frequency;
                _ = RefreshCoverAsync(session, media?.Thumbnail, ++coverRequest);
            }
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
        {
            mediaManager = null;
            ShowMedia("Медиа недоступны", "", null, null);
        }
        finally
        {
            readingMedia = false;
        }
    }

    private async Task RefreshCoverAsync(GlobalSystemMediaTransportControlsSession session,
        IRandomAccessStreamReference? reference, long request)
    {
        if (reference is null)
            return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var thumbnail = await reference.OpenReadAsync().AsTask(timeout.Token);
            if (thumbnail.Size is 0 or > 8 * 1024 * 1024)
                return;
            using var stream = thumbnail.AsStreamForRead();
            using var bytes = new MemoryStream((int)thumbnail.Size);
            await stream.CopyToAsync(bytes, timeout.Token);
            if (closed || !settings.ShowMedia || request != coverRequest || !Equals(session, recentPlayback.Selected))
                return;
            var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                bytes.GetBuffer().AsSpan(0, (int)bytes.Length)));
            if (fingerprint == coverFingerprint)
                return;
            bytes.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 128;
            image.StreamSource = bytes;
            image.EndInit();
            image.Freeze();
            coverFingerprint = fingerprint;
            SetCover(image);
        }
        catch (Exception e) when (e is IOException or COMException or NotSupportedException or
            ArgumentException or UnauthorizedAccessException or OperationCanceledException)
        {
            // A later metadata event or poll may supply artwork that is ready to read.
        }
    }

    private void SetCover(BitmapSource? artwork, bool keepContourTint = false)
    {
        var previous = CompactCover.ImageSource;
        bool swap = CanSlideArtwork && previous is not null && artwork is not null;
        long version = ++artworkVersion;
        CompactCover.ImageSource = PlayerCover.ImageSource = artwork;
        CoverFallback.Visibility = CompactCoverFallback.Visibility = VisibleWhen(artwork is null);
        var duration = !FullscreenEffectsReduced && artwork is not null
            ? IslandMotion.Duration(this, swap ? 350 : 270) : TimeSpan.Zero;
        if (swap)
        {
            CompactPreviousCover.ImageSource = PlayerPreviousCover.ImageSource = previous;
            AnimateArtwork(CompactPreviousArt, 1, 0, 0, -7, duration);
            AnimateArtwork(PlayerPreviousArt, 1, 0, 0, -12, duration, () =>
            {
                if (artworkVersion == version)
                    CompactPreviousCover.ImageSource = PlayerPreviousCover.ImageSource = null;
            });
        }
        else
        {
            CompactPreviousCover.ImageSource = PlayerPreviousCover.ImageSource = null;
            AnimateArtwork(CompactPreviousArt, 0, 0, 0, 0, TimeSpan.Zero);
            AnimateArtwork(PlayerPreviousArt, 0, 0, 0, 0, TimeSpan.Zero);
        }
        AnimateArtwork(CompactArtwork, swap ? 0 : 1, 1, swap ? 7 : 0, 0, swap ? duration : TimeSpan.Zero);
        AnimateArtwork(PlayerArt, 0, 1, swap ? 12 : 0, 0, duration);
        if (!keepContourTint)
        {
            coverColors = CoverPalette.GetColors(artwork);
            MusicWaves.SetContourColors(MusicColors, FullscreenEffectsReduced ? TimeSpan.Zero : IslandMotion.Duration(this, 500));
            if (swap)
                MusicWaves.StartCoverSweep();
        }
        UpdatePlayerPalette(FullscreenEffectsReduced ? TimeSpan.Zero : IslandMotion.Duration(this, 315));
        UpdateCompactMedia();
    }

    private void UpdatePlayerPalette(TimeSpan duration)
    {
        var accent = SeasonalMusicColors?.Primary ?? (PlayerCover.ImageSource is not null ? coverColors?.Primary : null);
        var colors = IslandPalette.PlayerColors(Resources, accent);
        SetPlayerColor("PlayerAccent", colors.Accent, duration);
        SetPlayerColor("PlayerAccentInk", colors.AccentInk, TimeSpan.Zero);
        SetPlayerColor("PlayerSecondary", colors.Secondary, duration);
        SetPlayerColor("PlayerSecondaryInk", colors.SecondaryInk, TimeSpan.Zero);
    }

    private void SetPlayerColor(string key, Color target, TimeSpan duration)
    {
        var previous = Resources.Contains(key) ? Resources[key] as SolidColorBrush : null;
        if (previous is not null && (Color)previous.GetAnimationBaseValue(SolidColorBrush.ColorProperty) == target &&
            (duration > TimeSpan.Zero || previous.Color == target))
            return;
        var brush = new SolidColorBrush(target);
        if (previous is not null && duration > TimeSpan.Zero && previous.Color != target)
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(previous.Color, target, duration)
            {
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        else
            brush.Freeze();
        Resources[key] = brush;
    }

    private bool CanSlideArtwork => settings.TrackCoverMotion && MotionEnabled && !FullscreenEffectsReduced;

    private static void AnimateArtwork(FrameworkElement artwork, double from, double to, double startX, double endX,
        TimeSpan duration, Action? complete = null)
    {
        artwork.Opacity = to;
        if (duration == TimeSpan.Zero)
        {
            artwork.BeginAnimation(OpacityProperty, null);
            artwork.RenderTransform = Transform.Identity;
            complete?.Invoke();
            return;
        }
        var offset = new TranslateTransform(endX, 0);
        artwork.RenderTransform = offset;
        if (startX != endX)
            offset.BeginAnimation(TranslateTransform.XProperty, IslandMotion.Ease(startX, endX, duration, bothEnds: true));
        var fade = IslandMotion.Ease(from, to, duration, bothEnds: true);
        if (complete is not null)
            fade.Completed += (_, _) => complete();
        artwork.BeginAnimation(OpacityProperty, fade);
    }

    private void ShowMedia(string title, string subtitle, GlobalSystemMediaTransportControlsSession? session,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? playback)
    {
        if (closed)
            return;

        if (!Equals(mediaSession, session))
        {
            if (mediaSession is not null)
            {
                mediaSession.TimelinePropertiesChanged -= MediaTimelineChanged;
                mediaSession.MediaPropertiesChanged -= MediaArtworkChanged;
            }
            mediaSession = session;
            if (mediaSession is not null)
            {
                mediaSession.TimelinePropertiesChanged += MediaTimelineChanged;
                mediaSession.MediaPropertiesChanged += MediaArtworkChanged;
            }
        }
        var controls = playback?.Controls;
        bool isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        Previous.IsEnabled = controls?.IsPreviousEnabled == true;
        Next.IsEnabled = controls?.IsNextEnabled == true;
        PlayPause.IsEnabled = controls?.IsPlayPauseToggleEnabled == true ||
            (isPlaying ? controls?.IsPauseEnabled == true : controls?.IsPlayEnabled == true);
        PlayPause.Content = isPlaying ? "\uE769" : "\uE768";
        AutomationProperties.SetName(PlayPause, isPlaying ? "Пауза" : "Воспроизвести");
        TrackTitle.Text = title;
        TrackSubtitle.Text = subtitle;
        TrackSubtitle.Visibility = VisibleWhen(subtitle.Length > 0);
        CompactTrack.Text = title;

        bool trackChanged = hasTrack != (session is not null);
        hasTrack = session is not null;
        if (!hasTrack && coverKey is not null)
        {
            coverKey = null;
            coverRequest++;
            nextCoverRead = 0;
            coverFingerprint = null;
            SetCover(null, keepContourTint: true);
        }
        if (trackChanged)
        {
            UpdateCompactMedia();
            UpdateDecorations();
            if (!expanded && !moved && windowHandle != IntPtr.Zero)
            {
                var grid = CreateGrid(DesktopPlacement.GetNearestWorkArea(anchor));
                var size = CompactSize();
                MoveAnchor(grid.Clamp(anchor, size.HalfWidth, size.Height));
                SetExpanded(false);
            }
        }
        if (playing != isPlaying)
        {
            playing = isPlaying;
            UpdateWave();
            UpdateMusicContour();
            UpdateDecorations();
        }

        double fraction = 0;
        var timeline = session?.GetTimelineProperties();
        mediaPosition = timeline is null ? TimeSpan.Zero : timeline.Position - timeline.StartTime;
        mediaPositionUpdated = timeline?.LastUpdatedTime ?? DateTimeOffset.MinValue;
        mediaRate = playback?.PlaybackRate is { } rate && double.IsFinite(rate) && rate is > 0 and <= 16 ? rate : 1;
        mediaDuration = timeline is not null && timeline.EndTime > timeline.StartTime ? timeline.EndTime - timeline.StartTime : null;
        if (mediaDuration is { } duration)
            fraction = Math.Clamp(PlaybackPosition().TotalSeconds / duration.TotalSeconds, 0, 1);
        UpdateTrackFinale();
        if ((double)Progress.GetAnimationBaseValue(ScaleTransform.ScaleXProperty) != fraction)
        {
            double previous = Progress.ScaleX;
            Progress.ScaleX = fraction;
            var transition = IslandMotion.Duration(this, playing && Math.Abs(fraction - previous) < .08 ? 690 : 220);
            Progress.BeginAnimation(ScaleTransform.ScaleXProperty, transition > TimeSpan.Zero
                ? IslandMotion.Ease(previous, fraction, transition) : null);
        }
    }

    private void UpdateTrackFinale()
    {
        double? remaining = playing && settings.TrackFinale && mediaDuration is { } duration
            ? (duration - PlaybackPosition()).TotalSeconds : null;
        MusicWaves.SetTrackFinale(remaining, mediaRate);
    }

    private bool NightModeActive => settings.MusicNightMode && settings.ShowMedia && hasTrack;

    private (Color Primary, Color Secondary)? SeasonalMusicColors =>
        settings.ActiveSeasonProfile.SeasonMusicColors ? CapsuleDecoration.MusicColors : null;
    private (Color Primary, Color Secondary)? MusicColors => SeasonalMusicColors ?? coverColors;
    internal Color? LyricTrackTint => MusicColors?.Primary;
    internal Color LyricAfterglowColor => LyricTrackTint ?? ((SolidColorBrush)Resources["IslandWave"]).Color;
    internal Brush IslandSurfaceFill => CapsuleSkin.Background;

    private void UpdateCompactMedia()
    {
        bool night = NightModeActive;
        CompactArt.Visibility = VisibleWhen(settings.ShowMedia && hasTrack);
        CompactTrack.Visibility = VisibleWhen(settings.ShowMedia && hasTrack && (!night || NightLyric.Visibility != Visibility.Visible));
        ClockText.Visibility = VisibleWhen(settings.ShowClock && !night);
        Wave.Visibility = VisibleWhen(settings.ShowMedia && !night);
        CharacterSlot.Visibility = VisibleWhen(settings.ShowCharacter && !night);
        CompactDate.Visibility = VisibleWhen(settings.ShowDate && !night);
        CompactBattery.Visibility = VisibleWhen(settings.ShowBattery && battery is not null && !night);
        CompactTrack.Margin = new Thickness(!night && settings.ShowClock && !settings.ShowCharacter ? 9 : 0, 0, 0, 0);
        Wave.Margin = new Thickness(settings.ShowClock || hasTrack ? 9 : 0, 0, 0, 0);
    }

    private void UpdateWave()
    {
        for (int index = 0; index < bars.Length; index++)
        {
            var bar = bars[index];
            bar.Fill = playing ? (Brush)Resources["IslandText"] : Brushes.DimGray;
            bar.BeginAnimation(HeightProperty, settings.ShowMedia && playing && MotionEnabled && !FullscreenEffectsReduced
                ? new DoubleAnimation(3 + index % 2, 10 + index % 3 * 2, TimeSpan.FromMilliseconds(Duration(310 + index * 84)))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                }
                : null);
        }
    }

    private async void ControlPlayback(object sender, RoutedEventArgs e)
    {
        if (mediaSession is not { } session)
            return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var request = sender == Previous ? session.TrySkipPreviousAsync() :
                sender == Next ? session.TrySkipNextAsync() :
                session.GetPlaybackInfo()?.Controls?.IsPlayPauseToggleEnabled == true ? session.TryTogglePlayPauseAsync() :
                playing ? session.TryPauseAsync() : session.TryPlayAsync();
            await request.AsTask(timeout.Token);
            await UpdateMediaAsync();
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
        {
            await UpdateMediaAsync();
        }
    }

    private async void ChangeOptions(object sender, RoutedEventArgs e)
    {
        ApplySiteOptions(settings with
        {
            ShowClock = ClockOption.IsChecked,
            ShowSeconds = SecondsOption.IsChecked,
            ShowMedia = MediaOption.IsChecked,
            AlwaysOnTop = TopmostOption.IsChecked
        });
        await UpdateMediaAsync();
    }

    private IslandSettings ApplySiteOptions(IslandSettings next)
    {
        int previousSize = settings.IslandSize;
        settings = (next with { Position = settings.Position, AnchorPosition = settings.AnchorPosition }).Normalize();
        bool resized = previousSize != settings.IslandSize;
        ApplyOptions();
        UpdateFullscreenEffects();
        if (dragStart is null && !docking)
        {
            var grid = CreateGrid(DesktopPlacement.GetNearestWorkArea(anchor));
            var size = CompactSize();
            MoveAnchor(grid.Clamp(anchor, size.HalfWidth, size.Height), force: resized);
        }
        else if (resized)
            MovePosition(visualAnchor, force: true);
        SetExpanded(expanded, immediate: !MotionEnabled);
        settings.Save();
        return settings;
    }

    private void OpenSettings(object sender, RoutedEventArgs e) => LaunchSettings();

    internal void LaunchSettings()
    {
        if (settingsSite is not { } site)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(site.Address) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            Trace.TraceWarning(error.Message);
        }
    }

    private void OpenTools(object sender, RoutedEventArgs e) => ShowTools(section: (sender as Button)?.Tag as string);

    private void OpenShortcut(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: "mixer" })
            OpenMixer(sender, e);
        else
            OpenTools(sender, e);
    }

    private void OpenMixer(object sender, RoutedEventArgs e)
    {
        SetMixerView(true);
        SetExpanded(true);
    }

    private void CloseMixer(object sender, RoutedEventArgs e)
    {
        SetMixerView(false);
        SetExpanded(true);
    }

    private void SetMixerView(bool show)
    {
        mixerOpen = show;
        PlayerContent.Visibility = VisibleWhen(!show);
        MixerView.Visibility = VisibleWhen(show);
        MixerControls.SetActive(show);
    }

    private void ShowTools(bool focusSearch = false, string? section = null)
    {
        if (!IslandSettings.ToolIds.Any(settings.IsToolVisible))
            return;
        if (!toolsOpen)
        {
            var panel = toolsWindow ?? new IslandToolsWindow(this, tools);
            toolsWindow = panel;
            toolsOpen = true;
            UpdateLyricsViews();
            ToolsHost.Content = panel;
            ToolsHost.Visibility = Visibility.Visible;
            panel.ApplySettings(settings, starting: true);
            UpdateToolsScale(panel);
            hoverTimer.Stop();
            DesktopPlacement.ConfigureToolWindow(windowHandle, activate: true);
            SetExpanded(false);
        }
        Activate();
        Dispatcher.BeginInvoke(() =>
        {
            if (!toolsOpen || toolsWindow is not { } panel)
                return;
            if (focusSearch || section == "search")
                panel.FocusSearch();
            else if (section is not null)
                panel.SelectSection(section);
        }, DispatcherPriority.Loaded);
    }

    internal void CloseTools()
    {
        if (!toolsOpen)
            return;
        toolsOpen = false;
        Keyboard.ClearFocus();
        DesktopPlacement.ConfigureToolWindow(windowHandle);
        SetExpanded(false);
    }

    private void ReleaseTools()
    {
        var panel = toolsWindow;
        toolsWindow = null;
        ToolsHost.Content = null;
        ToolsHost.Visibility = Visibility.Collapsed;
        panel?.Dispose();
    }

    private Size ToolsDimensions()
    {
        var area = DesktopPlacement.GetNearestWorkArea(anchor);
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Size(Math.Max(1, Math.Min(settings.PanelWidth, (area.Width - 12) / dpi.DpiScaleX)) / SizeFactor,
            Math.Max(1, Math.Min(settings.PanelHeight, (area.Height - 12) / dpi.DpiScaleY)) / SizeFactor);
    }

    private void UpdateToolsScale(IslandToolsWindow panel) =>
        panel.LayoutTransform = new ScaleTransform(1 / SizeFactor, 1 / SizeFactor);

    private void ReserveSurface(CapsuleShape start, CapsuleShape target, bool keepOrigin = false)
    {
        var bounds = new Rect(target.Left, target.Top, target.Width, target.Height);
        if (start.Width > 0)
            bounds.Union(new Rect(start.Left, start.Top, start.Width, start.Height));
        // Leave room for the shadow, music wave and character below the capsule.
        bounds.Inflate(30, 30);
        if (keepOrigin)
            bounds.Union(new Point(-SurfaceOffset.X, -SurfaceOffset.Y));
        SetSurfaceBounds(Math.Ceiling(bounds.Width), Math.Ceiling(bounds.Height), -bounds.X, -bounds.Y);
    }

    private void SetSurfaceBounds(double width, double height, double offsetX, double offsetY)
    {
        if (IslandSurface.Width == width && IslandSurface.Height == height &&
            SurfaceOffset.X == offsetX && SurfaceOffset.Y == offsetY)
            return;
        IslandSurface.Width = width;
        IslandSurface.Height = height;
        if (SurfaceOffset.X == offsetX && SurfaceOffset.Y == offsetY)
            return;
        SurfaceOffset.X = offsetX;
        SurfaceOffset.Y = offsetY;
        MovePosition(visualAnchor, force: true);
    }

    internal ScreenRectangle MonitorBounds() => DesktopPlacement.GetMonitorBounds(anchor);

    internal bool SetToolsHotkey(bool enabled)
    {
        bool success = DesktopPlacement.SetPanelHotkey(windowHandle, enabled);
        tools.Update(tools.State with { Hotkey = success && enabled });
        return success;
    }

    internal bool SetDownloadAlerts(bool enabled)
    {
        downloadsWatcher?.Dispose();
        downloadsWatcher = null;
        if (enabled)
        {
            try
            {
                downloadsWatcher = new FileSystemWatcher(IslandToolsState.DownloadsFolder);
                downloadsWatcher.Created += DownloadArrived;
                downloadsWatcher.Renamed += DownloadArrived;
                downloadsWatcher.EnableRaisingEvents = true;
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
            {
                downloadsWatcher?.Dispose();
                downloadsWatcher = null;
                return false;
            }
        }
        tools.Update(tools.State with { DownloadAlerts = enabled });
        return true;
    }

    private void DownloadArrived(object sender, FileSystemEventArgs e)
    {
        string extension = System.IO.Path.GetExtension(e.FullPath).ToLowerInvariant();
        if (extension is ".tmp" or ".crdownload" or ".part" or ".download" || !File.Exists(e.FullPath))
            return;
        Dispatcher.BeginInvoke(() =>
        {
            if (closed || DateTimeOffset.Now - lastDownloadNotice < TimeSpan.FromSeconds(1))
                return;
            lastDownloadNotice = DateTimeOffset.Now;
            NotifyTool("Загрузки · " + e.Name);
        });
    }

    internal LyricsLookup.Track? CurrentLyricsTrack =>
        settings.ShowMedia && coverKey is { } track ? new LyricsLookup.Track(track.Title.Trim(), track.Artist.Trim(), mediaAlbum) : null;

    internal IReadOnlyList<ToolLookups.SongLine>? CurrentLyricLines =>
        CurrentLyricsResult?.Lines;

    internal ToolLookups.LyricsResult? CurrentLyricsResult =>
        CurrentLyricsTrack is { } track ? lyrics.Get(track) : null;

    internal bool SearchingCurrentLyrics =>
        CurrentLyricsTrack is { } track && lyrics.IsSearching(track);

    internal Task<ToolLookups.LyricsResult?> SearchCurrentLyricsAsync(bool manual)
    {
        if (closed || CurrentLyricsTrack is not { } track)
            return Task.FromResult<ToolLookups.LyricsResult?>(null);
        TimeSpan? duration = null;
        try
        {
            var timeline = mediaSession?.GetTimelineProperties();
            if (timeline is not null && timeline.EndTime > timeline.StartTime)
                duration = timeline.EndTime - timeline.StartTime;
        }
        catch (Exception error) when (error is COMException or InvalidOperationException) { }
        return lyrics.SearchAsync(track, duration, manual);
    }

    internal ToolLookups.SongLine? ActiveLyric() =>
        CurrentLyricLines is { Count: > 0 } lines && CurrentSong() is { } song
            ? lines.LastOrDefault(line => line.Time <= LyricsPosition(song.Position)) : null;

    private void UpdateLyricsViews()
    {
        var song = settings.LyricsDisplay == "off" ? null : CurrentSong();
        var lines = song is null ? null : CurrentLyricLines;
        if (playing && IsVisible && !toolsOpen && (lines is { Count: > 0 } ||
            (settings.LyricsDisplay == "puppet" && puppetLyrics is { HasTimeline: true })))
            karaokeTimer.Start();
        else
            karaokeTimer.Stop();
        var position = LyricsPosition(song?.Position ?? TimeSpan.Zero);
        var line = lines?.LastOrDefault(row => row.Time <= position);
        string text = line?.Text ?? "";
        bool inMain = settings.LyricsDisplay == "inline";
        string inline = inMain ? text : "";
        inlineKaraokeCue = inMain ? line : null;
        nightKaraokeCue = NightModeActive ? line : null;
        lyricsPosition = position;
        compactLyricsTransition.Show(NightModeActive ? "" : inline, immediate: NightModeActive);
        inlineLyricsTransition.Show(inline);
        nightLyricsTransition.Show(nightKaraokeCue?.Text ?? "", immediate: !NightModeActive);
        compactKaraoke.Update(inlineKaraokeCue, position);
        inlineKaraoke.Update(inlineKaraokeCue, position);
        nightKaraoke.Update(nightKaraokeCue, position);
        bool canFloat = !toolsOpen && IsVisible && IsLoaded;
        if (settings.LyricsDisplay == "scatter" && CurrentLyricsTrack is { } track)
        {
            UpdateScatteredLyrics(track, line, show: canFloat);
            foreach (var capsule in scatteredLyrics)
                capsule.UpdateKaraoke(position);
        }
        else
            ClearScatteredLyrics(animate: canFloat);
        if (settings.LyricsDisplay == "puppet")
        {
            if (puppetLyrics is null && canFloat && playing && lines is { Count: > 0 } && CurrentLyricsTrack is not null)
                puppetLyrics = new PuppetLyrics(this, settings, () => LyricsPosition(PlaybackPosition()));
            if (puppetLyrics is { } puppet)
            {
                RepositionPuppet(puppet);
                if (CurrentLyricsTrack is { } puppetTrack)
                    puppet.Update(puppetTrack, line, lines ?? [], position, canFloat && playing, mediaPositionUpdated, mediaRate);
                else if (!canFloat || !playing)
                    puppet.Retract(animate: canFloat);
            }
        }
        else if (puppetLyrics is { } obsolete)
        {
            obsolete.Dismiss();
            puppetLyrics = null;
        }
        if (settings.LyricsDisplay != "separate" || text.Length == 0 || !canFloat)
        {
            floatingLyrics?.HideLine(animate: canFloat);
            return;
        }
        var area = DesktopPlacement.GetNearestWorkArea(anchor);
        if (floatingLyrics is null)
        {
            floatingLyrics = new LyricsCapsule(this);
            floatingLyrics.ApplySettings(settings);
        }
        if (floatingLyrics.KaraokeCue != line)
        {
            floatingLyrics.SetKaraokeCue(line, LyricEnd(line, lines));
            floatingLyrics.SetNextLine(NextLyric(line, lines));
        }
        floatingLyrics.UpdateKaraoke(position);
        var gameArea = GameLyricArea(area);
        floatingLyrics.ShowLine(text, CurrentCapsuleBounds(), gameArea ?? area, centerInArea: gameArea is not null);
    }

    internal static string? NextLyric(ToolLookups.SongLine? line, IReadOnlyList<ToolLookups.SongLine>? lines) =>
        line is null ? null : lines?.FirstOrDefault(next => next.Time > line.Time && !string.IsNullOrWhiteSpace(next.Text))?.Text;

    private void OnNightLyricChanged()
    {
        nightKaraoke.Update(nightKaraokeCue, lyricsPosition);
        UpdateCompactMedia();
        if (!closed && IsLoaded && !expanded && !toolsOpen && dragStart is null && !docking)
            SetExpanded(false);
    }

    internal static TimeSpan? LyricEnd(ToolLookups.SongLine? line, IReadOnlyList<ToolLookups.SongLine>? lines)
    {
        if (line is null)
            return null;
        if (line.Words is { Count: > 0 } words)
            return words.Max(word => word.End);
        TimeSpan estimate = line.Time + TimeSpan.FromSeconds(Math.Clamp(line.Text.Length / 12d, .65, 4.4));
        if (lines?.FirstOrDefault(next => next.Time > line.Time) is { } following)
            return estimate < following.Time ? estimate : following.Time;
        return estimate;
    }

    private void OnInlineLyricChanged(KaraokeHighlight highlight, bool whenExpanded)
    {
        highlight.Update(inlineKaraokeCue, lyricsPosition);
        if (!closed && IsLoaded && expanded == whenExpanded && !toolsOpen && dragStart is null && !docking)
            SetExpanded(expanded);
    }

    private void UpdateScatteredLyrics(LyricsLookup.Track track, ToolLookups.SongLine? line, bool show)
    {
        var area = DesktopPlacement.GetNearestWorkArea(anchor);
        var gameArea = GameLyricArea(area);
        area = gameArea ?? area;
        if (scatterTrack != track || !scatterArea.Equals(area) ||
            (playing && show && lastScatteredLine is { } previousLine &&
                lyricsPosition < previousLine.Time - TimeSpan.FromMilliseconds(650)))
            ClearScatteredLyrics(animate: true);

        scatterTrack = track;
        scatterArea = area;
        while (scatteredLyrics.Count > settings.LyricsCapsuleLifetime)
            scatteredLyrics.Dequeue().Dismiss(animate: true);
        if (!playing || !show)
        {
            foreach (var capsule in scatteredLyrics)
                capsule.PauseScatter(animate: show);
            return;
        }
        foreach (var capsule in scatteredLyrics)
            capsule.ResumeScatter();
        if (line is null || (lastScatteredLine is { } last && line.Time <= last.Time) ||
            string.IsNullOrWhiteSpace(line.Text))
            return;
        lastScatteredLine = line;
        var recycled = scatteredLyrics.Count == settings.LyricsCapsuleLifetime ? scatteredLyrics.Dequeue() : null;

        (ScreenPoint Point, int MaxDistance)? nearCursor = null;
        if (gameArea is null && settings.LyricsScatterPlacement == "cursor" && DesktopPlacement.TryGetPointer(out var pointer))
        {
            area = DesktopPlacement.GetNearestWorkArea(pointer);
            nearCursor = (pointer, settings.LyricsCursorDistance);
        }

        var occupied = new List<ScreenRectangle> { CurrentCapsuleBounds() };
        foreach (var capsule in scatteredLyrics)
            if (capsule.TryGetBounds(out var bounds))
                occupied.Add(bounds);
        var next = recycled ?? new LyricsCapsule(this);
        var lines = CurrentLyricLines;
        var lyricEnd = LyricEnd(line, lines);
        double spring = nearCursor is not null && settings.LyricsBeatEntrance && !FullscreenEffectsReduced &&
            lastMusicAccent != 0 && Stopwatch.GetElapsedTime(lastMusicAccent).TotalMilliseconds <= 220
            ? lastAccentStrength : 0;
        if (recycled is null)
        {
            next.ApplySettings(settings);
            next.SetKaraokeCue(line, lyricEnd);
            next.SetNextLine(NextLyric(line, lines));
            next.UpdateKaraoke(lyricsPosition);
            next.Scatter(line.Text, area, occupied, nearCursor);
        }
        else
        {
            next.SetNextLine(NextLyric(line, lines));
            next.Reuse(line.Text, area, occupied, nearCursor, spring);
            next.SetKaraokeCue(line, lyricEnd);
            next.UpdateKaraoke(lyricsPosition);
        }
        foreach (var capsule in scatteredLyrics)
            capsule.RetirePreview();
        scatteredLyrics.Enqueue(next);
    }

    private static bool IsMediaPlaying(GlobalSystemMediaTransportControlsSession candidate) =>
        candidate.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    private void MediaPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (closed || !settings.ShowMedia || !recentPlayback.Sessions.Contains(sender))
                return;
            try
            {
                recentPlayback.Observe(sender, IsMediaPlaying(sender));
                if (Equals(sender, recentPlayback.Selected))
                    _ = UpdateMediaAsync();
            }
            catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException)
            {
                // The session can disconnect before its playback event reaches the dispatcher.
            }
        });
    }

    private void MediaTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) =>
        QueueMediaRefresh(sender);

    private void MediaArtworkChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (closed || !Equals(sender, recentPlayback.Selected))
                return;
            coverRequest++;
            nextCoverRead = 0;
            _ = UpdateMediaAsync();
        });
    }

    private void QueueMediaRefresh(GlobalSystemMediaTransportControlsSession sender)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!closed && ReferenceEquals(sender, mediaSession))
                _ = UpdateMediaAsync();
        });
    }

    private void ClearScatteredLyrics(bool animate)
    {
        while (scatteredLyrics.TryDequeue(out var capsule))
            capsule.Dismiss(animate);
        scatterTrack = null;
        lastScatteredLine = null;
    }

    private ScreenRectangle CurrentCapsuleBounds() => CapsuleBounds(currentShape);

    private double CapsuleRadiusInPixels() =>
        currentShape.Radius * VisualTreeHelper.GetDpi(this).DpiScaleX * SizeFactor;

    private ScreenRectangle CapsuleBounds(CapsuleShape shape)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX * SizeFactor;
        double sy = dpi.DpiScaleY * SizeFactor;
        int left = anchor.X + Pixels(shape.Left - AnchorX, sx);
        int top = anchor.Y + Pixels(shape.Top - AnchorY, sy);
        return new ScreenRectangle { Left = left, Top = top, Right = left + Pixels(shape.Width, sx),
            Bottom = top + Pixels(shape.Height, sy) };
    }

    private void PositionFloatingLyrics()
    {
        if (floatingLyrics is { IsVisible: true } floating)
        {
            var area = DesktopPlacement.GetNearestWorkArea(anchor);
            var gameArea = GameLyricArea(area);
            floating.Position(CurrentCapsuleBounds(), gameArea ?? area, centerInArea: gameArea is not null);
        }
        if (puppetLyrics is { } puppet)
            RepositionPuppet(puppet);
    }

    private void RepositionPuppet(PuppetLyrics puppet)
    {
        var area = DesktopPlacement.GetNearestWorkArea(anchor);
        var bounds = CurrentCapsuleBounds();
        puppet.SetIslandOcclusion(bounds, CapsuleRadiusInPixels());
        puppet.Reposition(bounds, area, GameLyricArea(area), IsHoverTransition && currentShape.Open != morphTo.Open,
            VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    internal (string Title, string Artist, TimeSpan Position)? CurrentSong()
    {
        if (!settings.ShowMedia || !hasTrack || mediaSession is null)
            return null;
        return (TrackTitle.Text, coverKey?.Artist ?? "", PlaybackPosition());
    }

    private TimeSpan PlaybackPosition() => playing && mediaPositionUpdated != DateTimeOffset.MinValue
        ? mediaPosition + (DateTimeOffset.UtcNow - mediaPositionUpdated) * mediaRate : mediaPosition;

    private TimeSpan LyricsPosition(TimeSpan position) =>
        position + TimeSpan.FromMilliseconds(settings.LyricsTimingOffset);

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        if (toolsOpen || currentShape.Tools > 0 || mixerOpen)
            return;
        Point cursor = Capsule.PointToScreen(e.GetPosition(Capsule));
        StopMovement();
        Capsule.CaptureMouse();
        hoverTimer.Stop();
        dragStart = (cursor, anchor);
        dragSize = CompactSize();
        lastDragCursor = null;
        moved = false;
        UpdateDecorations();
        StartMovement();
    }

    private void TrackDrag(Point cursor)
    {
        if (dragStart is not { } start || lastDragCursor == cursor)
            return;
        lastDragCursor = cursor;
        Vector delta = cursor - start.Cursor;
        var dpi = VisualTreeHelper.GetDpi(this);
        if (!moved && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance * dpi.DpiScaleX &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance * dpi.DpiScaleY)
            return;

        if (!moved)
        {
            moved = true;
            SetExpanded(false);
        }

        var area = DesktopPlacement.GetNearestWorkArea(new ScreenPoint((int)cursor.X, (int)cursor.Y));
        var grid = CreateGrid(area);
        var size = dragSize;
        var target = grid.Clamp(new ScreenPoint(start.Anchor.X + (int)Math.Round(delta.X),
            start.Anchor.Y + (int)Math.Round(delta.Y)), size.HalfWidth, size.Height);
        var nearest = grid.Nearest(target, size.HalfWidth, size.Height);
        snapTarget = settings.SnapToGrid ? nearest : target;
        double radius = Math.Min(25 * dpi.DpiScaleX, grid.Step * .48);
        followTarget = new Point(
            Mix(target.X, snapTarget.X, 1 - IslandMotion.SmoothStep(Math.Abs(target.X - snapTarget.X) / radius)),
            Mix(target.Y, snapTarget.Y, 1 - IslandMotion.SmoothStep(Math.Abs(target.Y - snapTarget.Y) / radius)));
        if (!MotionEnabled)
            MovePosition(followTarget);

        if (settings.ShowGrid && (!FullscreenEffectsReduced || settings.SnapToGrid))
        {
            snapWindow ??= new SnapGridWindow(Topmost);
            snapWindow.Update(windowHandle, grid, nearest, size.HalfWidth * 2, size.Height,
                settings.SnapToGrid, settings.CornerRoundness, MotionEnabled ? Duration(170) : 0, FullscreenEffectsReduced);
        }
        else
        {
            snapWindow?.Close();
            snapWindow = null;
        }
    }

    private void ReleaseDrag(object sender, MouseButtonEventArgs e)
    {
        if (dragStart is not null)
        {
            if (DesktopPlacement.TryGetPointer(out var pointer))
                TrackDrag(new Point(pointer.X, pointer.Y));
            FinishDrag();
        }
    }

    private void EndDrag(object sender, MouseEventArgs e)
    {
        if (dragStart is not null && !DesktopPlacement.IsDragButtonDown())
            FinishDrag();
    }

    private void FinishDrag()
    {
        dragStart = null;
        if (Capsule.IsMouseCaptured)
            Capsule.ReleaseMouseCapture();

        if (!moved)
        {
            StopMovement();
            CheckHover();
            return;
        }

        moved = false;
        SavePosition(snapTarget);
        if (!MotionEnabled || ((visualAnchor - new Point(snapTarget.X, snapTarget.Y)).Length < .5 &&
            movementVelocity.Length < .02))
        {
            MoveAnchor(snapTarget);
            StopMovement();
            return;
        }

        docking = true;
        dockElapsed = 0;
        movementVelocity *= .45;
        snapWindow?.FadeOut(Duration(240));
        StartMovement();
    }

    private void StartMovement()
    {
        if (renderingMovement)
            return;
        lastMovementFrame = null;
        renderingMovement = true;
        MotionFrames.Subscribe(RenderMovement);
    }

    private void StopMovement()
    {
        if (renderingMovement)
            MotionFrames.Unsubscribe(RenderMovement);
        renderingMovement = docking = false;
        movementVelocity = new Vector();
        snapWindow?.Close();
        snapWindow = null;
        UpdateDecorations();
    }

    private void RenderMovement(TimeSpan timestamp)
    {
        if (dragStart is not null && DesktopPlacement.TryGetPointer(out var pointer))
        {
            TrackDrag(new Point(pointer.X, pointer.Y));
            if (!DesktopPlacement.IsDragButtonDown())
                FinishDrag();
        }
        if (renderingMovement)
            AdvanceMovement(timestamp);
    }

    private void AdvanceMovement(TimeSpan time)
    {
        double elapsed = lastMovementFrame is { } previous
            ? Math.Max(0, (time - previous).TotalMilliseconds) : 0;
        lastMovementFrame = time;
        if (docking)
        {
            dockElapsed += elapsed;
            var destination = new Point(snapTarget.X, snapTarget.Y);
            if (!MotionEnabled || dockElapsed >= Duration(700) ||
                ((visualAnchor - destination).Length < .5 && movementVelocity.Length < .02))
            {
                MovePosition(destination);
                StopMovement();
                return;
            }
            FollowPosition(destination, elapsed, Duration(54));
        }
        else if (moved && MotionEnabled)
            FollowPosition(followTarget, elapsed, Math.Clamp(Duration(20), 14, 32));
    }

    private void FollowPosition(Point target, double elapsed, double timeConstant)
    {
        // Critically damped movement keeps its velocity when the pointer changes direction.
        double decay = Math.Exp(-elapsed / timeConstant);
        Vector delta = visualAnchor - target;
        Vector adjusted = movementVelocity + delta / timeConstant;
        movementVelocity = (movementVelocity - adjusted * (elapsed / timeConstant)) * decay;
        MovePosition(target + (delta + adjusted * elapsed) * decay);
    }

    private static int Pixels(double dips, double scale) => (int)Math.Round(dips * scale);

    private (int HalfWidth, int Height) CompactSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var dimensions = CompactDimensions();
        return (Pixels(dimensions.Width / 2, dpi.DpiScaleX * SizeFactor),
            Pixels(dimensions.Height, dpi.DpiScaleY * SizeFactor));
    }

    private SnapGrid CreateGrid(ScreenRectangle area)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return new SnapGrid(area, Pixels(settings.GridSize, dpi.DpiScaleX), Pixels(12, dpi.DpiScaleY), Pixels(8, dpi.DpiScaleX));
    }

    private void MoveAnchor(ScreenPoint target, bool force = false) => MovePosition(new Point(target.X, target.Y), force);

    private void MovePosition(Point target, bool force = false)
    {
        visualAnchor = target;
        var rounded = new ScreenPoint((int)Math.Round(target.X), (int)Math.Round(target.Y));
        if (!force && anchor == rounded)
            return;
        anchor = rounded;
        var dpi = VisualTreeHelper.GetDpi(this);
        DesktopPlacement.Move(windowHandle,
            new ScreenPoint(anchor.X - Pixels(AnchorX + SurfaceOffset.X, dpi.DpiScaleX * SizeFactor),
                anchor.Y - Pixels(AnchorY + SurfaceOffset.Y, dpi.DpiScaleY * SizeFactor)));
        PositionFloatingLyrics();
    }

    private void PlaceIsland(ScreenPoint? position)
    {
        var grid = CreateGrid(DesktopPlacement.GetWorkArea(position));
        var size = CompactSize();
        MoveAnchor(grid.Clamp(position ?? new ScreenPoint(grid.CenterX, grid.FirstY), size.HalfWidth, size.Height));
        SetExpanded(false, immediate: true);
    }

    private void SavePosition(ScreenPoint? position)
    {
        settings = settings with { Position = null, AnchorPosition = position };
        settings.Save();
    }

    private void ResetPosition(object sender, RoutedEventArgs e)
    {
        StopMovement();
        PlaceIsland(null);
        SavePosition(null);
    }

    private void CloseIsland(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        clockTimer.Stop();
        mediaTimer.Stop();
        karaokeTimer.Stop();
        puppetLyrics?.Dismiss();
        if (mediaSession is not null)
        {
            mediaSession.TimelinePropertiesChanged -= MediaTimelineChanged;
            mediaSession.MediaPropertiesChanged -= MediaArtworkChanged;
        }
        foreach (var session in recentPlayback.Sessions)
            session.PlaybackInfoChanged -= MediaPlaybackChanged;
        hoverTimer.Stop();
        hoverPoll.Stop();
        MixerControls.SetActive(false);
        StopMovement();
        DesktopPlacement.RemoveClipboardFormatListener(windowHandle);
        DesktopPlacement.SetPanelHotkey(windowHandle, false);
        DesktopPlacement.SetPuppetPlacementResetHotkey(windowHandle, false);
        downloadsWatcher?.Dispose();
        notifications.Dispose();
        lyrics.Dispose();
        notificationSound.Dispose();
        musicBeat.Dispose();
        MusicWaves.SetMusicContour(false, false, 0, BassShape, TimeSpan.Zero);
        banners.Apply(false);
        ConfigureWaves(false);
        Character.SetPose(Rect.Empty, 0, false, false);
        settingsSite?.Dispose();
        toolsWindow?.Dispose();
        base.OnClosed(e);
    }
}
