using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Island;

internal sealed class PuppetLyrics : Window
{
    private static readonly TimeSpan Lead = TimeSpan.FromSeconds(3);
    private const int MaxArms = 16;
    private const double PlacementShift = 132;
    private const double DefaultFormationShare = .36;

    private sealed class Slot(ToolLookups.SongLine cue, LyricsCapsule box, Attachment attachment, double formationStart)
    {
        public ToolLookups.SongLine Cue { get; set; } = cue;
        public LyricsCapsule Box { get; } = box;
        public Attachment Attachment { get; } = attachment;
        public double FormationStart { get; } = formationStart;
        public double Progress;
        public bool Retiring;
        public TimeSpan? DetachedPosition;
        public double DetachedRhythm;
        public TimeSpan PaintUntil;
        public TimeSpan? PaintedPosition;
        public (Arm Natural, ScreenRectangle Area, int Width, int Height)? PlacementKey;
        public Arm? PlannedArm;
        public Rect[]? BlockedBy;
        public ScreenPoint? PreferredCenter;
        public bool CanDrag;
    }

    internal readonly record struct Arm(Point Root, Point Bend1, Point Bend2, Point Tip, int Direction,
        double TipRadius = 1.8, double PulseAt = 0, double PulseStrength = 0, double RootOffset = .5);
    internal readonly record struct Attachment(double Root, double Drift, double Reach, double Bend, bool PreferAbove)
    {
        public static Attachment Randomized()
        {
            var random = Random.Shared;
            double side = random.Next(2) == 0 ? -1 : 1;
            return new Attachment(.13 + random.NextDouble() * .74, side * (38 + random.NextDouble() * 108),
                119 + random.NextDouble() * 155, 8 + random.NextDouble() * 28, random.Next(2) == 0);
        }
    }

    private readonly MainWindow island;
    private readonly ArmSurface surface = new();
    private readonly List<Slot> slots = [];
    private readonly Func<TimeSpan> playbackPosition;
    private IslandSettings settings;
    private LyricsLookup.Track? track;
    private readonly Queue<Attachment> recentAttachments = new();
    private TimeSpan position;
    private TimeSpan? previousPosition;
    private TimeSpan? reportedPosition;
    private DateTimeOffset reportTimestamp;
    private long previousSample;
    private double clockRate = 1;
    private bool projectingClock;
    private (bool Backward, long Since, DateTimeOffset Report)? pendingSeek;
    private ToolLookups.SongLine? activeCue;
    private IReadOnlyList<ToolLookups.SongLine> cueSheet = [];
    private TimeSpan? finalLyricEnd;
    private bool playing;
    private ScreenRectangle source, area;
    private ScreenRectangle? gameZone;
    private bool followingHover;
    private IntPtr handle;
    private ScreenRectangle viewport;
    private ScreenRectangle viewportArea;
    private TimeSpan? previousFrame;
    private long lastWordFrame;
    private long beatStarted, finaleStarted, effectFrame;
    private double beatStrength, rhythm, rhythmTarget;
    private Slot? finaleSlot;
    private const double PulseDuration = .46;
    private const double FinaleDuration = .60;
    private bool updating;
    private bool closed;
    private double scale = 1;
    private ScreenPoint? preferredCenter;
    private Slot? dragTarget;
    private Slot? dragging;
    private ScreenPoint dragStart;
    private Vector dragOffset;
    private bool dragMoved;

    public bool HasTimeline => cueSheet.Count > 0;

    // The arm overlay has no accessible controls. Lyric text lives in separate windows.
    protected override AutomationPeer? OnCreateAutomationPeer() => null;

    public PuppetLyrics(MainWindow island, IslandSettings settings, Func<TimeSpan> playbackPosition)
    {
        this.island = island;
        this.settings = settings;
        this.playbackPosition = playbackPosition;
        Owner = island;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Width = Height = 1;
        Content = surface;
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            DesktopPlacement.ConfigureToolWindow(handle, clickThrough: true);
            IslandMotion.ApplyRenderMode(handle, software: true);
        };
        ApplySettings(settings);
    }

    public void ApplySettings(IslandSettings updated)
    {
        settings = updated;
        if (!settings.PuppetBeatPulse)
            beatStarted = 0;
        IslandMotion.SetSpeed(this, settings.Animate ? settings.AnimationSpeed : 0);
        SetTopmost(settings.AlwaysOnTop || island.MinecraftOverlayActive);
        surface.Fill = (SolidColorBrush)island.Resources["IslandFill"];
        surface.IslandGradient = island.IslandSurfaceFill as LinearGradientBrush;
        surface.InvalidateVisual();
        Opacity = settings.IslandOpacity / 100d;
        foreach (var slot in slots)
        {
            slot.Box.ApplySettings(settings);
            slot.PaintedPosition = null;
        }
        TrimHistory();
        PaintWords();
        Refresh();
    }

    public void SetTopmost(bool topmost)
    {
        Topmost = topmost;
        foreach (var slot in slots)
            slot.Box.Topmost = topmost;
    }

    public void SetReducedDecorationMotion(bool reduced)
    {
        foreach (var slot in slots)
            slot.Box.SetReducedDecorationMotion(reduced);
    }

    public void SetIslandOcclusion(ScreenRectangle bounds, double radius) =>
        surface.SetOcclusion(bounds, radius);

    public void Reposition(ScreenRectangle bounds, ScreenRectangle workArea, ScreenRectangle? zone, bool hoverMorph,
        double monitorScale)
    {
        bool preservePlacement = followingHover || hoverMorph;
        followingHover = hoverMorph;
        bool zoneChanged = !Nullable.Equals(gameZone, zone);
        bool displayChanged = !area.Equals(workArea) || scale != monitorScale;
        if (source.Equals(bounds) && !displayChanged && !zoneChanged)
            return;
        if (zoneChanged)
        {
            StopDrag();
            foreach (var slot in slots)
                slot.PlacementKey = null;
        }
        source = bounds;
        area = workArea;
        gameZone = zone;
        scale = monitorScale;
        Render(IslandMotion.Duration(this, 1) > TimeSpan.Zero, preservePlacement && !displayChanged && !zoneChanged);
    }

    public void Update(LyricsLookup.Track currentTrack, ToolLookups.SongLine? line,
        IReadOnlyList<ToolLookups.SongLine> lines, TimeSpan now, bool show, DateTimeOffset timelineReport, double rate)
    {
        long sample = Stopwatch.GetTimestamp();
        bool trackChanged = track is not { } old || !SameTrack(old, currentTrack);
        if (trackChanged)
        {
            BeginTrackTransition();
            position = now;
            previousPosition = null;
            reportedPosition = null;
            cueSheet = [];
            finalLyricEnd = null;
        }
        bool hadCueSheet = cueSheet.Count > 0;
        if (lines.Count > 0 && !ReferenceEquals(cueSheet, lines))
        {
            cueSheet = lines;
            finalLyricEnd = MainWindow.LyricEnd(
                lines.LastOrDefault(row => !string.IsNullOrWhiteSpace(row.Text)), lines);
            foreach (var slot in slots)
                if (slot.DetachedPosition is null && lines.FirstOrDefault(row => SameCue(slot.Cue, row)) is { } revised)
                    UpdateCue(slot, revised, lines);
        }
        else if (lines.Count == 0 && cueSheet.Count > 0)
        {
            lines = cueSheet;
            line = lines.LastOrDefault(row => row.Time <= now);
        }
        track = currentTrack;
        if (!show)
        {
            pendingSeek = null;
            Retract(animate: true);
            return;
        }

        TimeSpan projected = playing ? ProjectedPosition(sample) : position;
        bool seek = false;
        // Some sessions repeat a position until their next timeline report.
        bool useProjection = playing && previousPosition is not null &&
            (timelineReport == DateTimeOffset.MinValue || (timelineReport == reportTimestamp && reportedPosition == now));
        bool suspicious = false;
        bool returningToLastLine = IsLyricFinished && finalLyricEnd is { } end && now < end;
        if (hadCueSheet && lines.Count > 0 && (!SameCue(activeCue, line) || returningToLastLine) &&
            previousPosition is { } previous)
        {
            bool backward = now < previous - TimeSpan.FromMilliseconds(1050);
            bool forward = now > projected + TimeSpan.FromMilliseconds(1050);
            if (backward || forward)
            {
                suspicious = true;
                if (pendingSeek is not { } pending || pending.Backward != backward)
                    pendingSeek = pending = (backward, sample, timelineReport);
                // The media poll is one second apart. Rendering the same report again does not confirm a seek.
                double wait = pending.Report == timelineReport ? 1350 : 150;
                useProjection = timelineReport == DateTimeOffset.MinValue ||
                    Stopwatch.GetElapsedTime(pending.Since, sample).TotalMilliseconds < wait;
                if (!useProjection)
                {
                    BeginTrackTransition();
                    seek = true;
                }
            }
        }
        if (!suspicious)
            pendingSeek = null;
        if (useProjection)
        {
            if (projected > position)
                position = projected;
        }
        else
        {
            pendingSeek = null;
            if (playing && !seek && now < position)
            {
                // Slow the displayed clock on small backward corrections instead of holding a word.
                var eased = ProjectedPosition(sample, .65);
                position = eased > position ? eased : position;
            }
            else
                position = now;
            previousPosition = position;
            reportedPosition = now;
            reportTimestamp = timelineReport;
            previousSample = sample;
            clockRate = rate;
        }
        if (position != now && lines.Count > 0)
            line = lines.LastOrDefault(row => row.Time <= position);
        projectingClock = useProjection;

        playing = true;
        if (IsLyricFinished)
        {
            if (slots.Count > 0)
            {
                RetireFinishedLyrics();
                Refresh();
            }
            return;
        }
        if (line is not null && !string.IsNullOrWhiteSpace(line.Text))
        {
            activeCue = line;
            Add(line, lines);
        }
        if (IslandMotion.Duration(this, 1) > TimeSpan.Zero)
        {
            var until = position + Lead;
            foreach (var next in lines.Where(row => row.Time > position && row.Time <= until &&
                !string.IsNullOrWhiteSpace(row.Text)).Take(7))
                Add(next, lines);
        }
        TrimHistory();
        PaintWords();
        Refresh(renderImmediately: trackChanged || seek);
    }

    private bool IsLyricFinished => finalLyricEnd is { } end && position >= end;

    private void RetireFinishedLyrics()
    {
        if (Age(finaleStarted) >= FinaleDuration && IslandMotion.Duration(this, 1) > TimeSpan.Zero)
        {
            finaleSlot = slots.Where(slot => !slot.Retiring && slot.Cue.Time <= position).MaxBy(slot => slot.Cue.Time);
            if (finaleSlot is not null)
                finaleStarted = Stopwatch.GetTimestamp();
        }
        foreach (var slot in slots)
            slot.Retiring = true;
        beatStarted = 0;
        rhythmTarget = 0;
    }

    public void ReactToMusic(MusicPulse pulse)
    {
        if (closed || !playing || slots.Count == 0 || IsLyricFinished || IslandMotion.Duration(this, 1) == TimeSpan.Zero)
            return;
        if (pulse.Accent > 0)
            foreach (var slot in slots)
                slot.Box.ReactToBass(pulse.Accent);
        rhythmTarget = Math.Clamp(pulse.Bass * .72 + pulse.Impact * .28, 0, 1);
        if (settings.PuppetBeatPulse && pulse.Accent >= .32 && Age(beatStarted) >= PulseDuration + .12)
        {
            beatStarted = Stopwatch.GetTimestamp();
            beatStrength = pulse.Accent;
        }
        Refresh(renderImmediately: false);
    }

    private static double Age(long start) => start == 0 ? double.PositiveInfinity : Stopwatch.GetElapsedTime(start).TotalSeconds;

    private bool EffectsMoving => slots.Count > 0 && (Age(finaleStarted) < FinaleDuration ||
        playing && (Age(beatStarted) < PulseDuration + .16 || Math.Abs(rhythmTarget - rhythm) > .012));

    private void PaintWords()
    {
        long now = Stopwatch.GetTimestamp();
        if (lastWordFrame != 0 && Stopwatch.GetElapsedTime(lastWordFrame, now).TotalMilliseconds < 24)
            return;
        lastWordFrame = now;
        foreach (var slot in slots)
        {
            if (slot.DetachedPosition is not null || slot.Cue.Time > position || slot.PaintedPosition == position ||
                (slot.PaintedPosition >= slot.PaintUntil && position >= slot.PaintUntil))
                continue;
            slot.Box.UpdateKaraoke(position);
            slot.PaintedPosition = position;
        }
    }

    private TimeSpan ProjectedPosition(long sample, double rateFactor = 1) =>
        previousPosition is { } trusted
            ? trusted + Stopwatch.GetElapsedTime(previousSample, sample) * (clockRate * rateFactor)
            : position;

    private static bool SameTrack(LyricsLookup.Track a, LyricsLookup.Track b) =>
        a.Title == b.Title && a.Artist == b.Artist &&
        (a.Album == b.Album || a.Album.Length == 0 || b.Album.Length == 0);

    private static bool SameCue(ToolLookups.SongLine? a, ToolLookups.SongLine? b) =>
        a?.Time == b?.Time && a?.Text == b?.Text;

    private void Add(ToolLookups.SongLine cue, IReadOnlyList<ToolLookups.SongLine> lines)
    {
        if (slots.FirstOrDefault(slot => slot.DetachedPosition is null && SameCue(slot.Cue, cue)) is { } existing)
        {
            UpdateCue(existing, cue, lines);
            return;
        }
        if (slots.Count >= MaxArms)
            return;
        var box = new LyricsCapsule(island);
        box.ApplySettings(settings);
        var end = MainWindow.LyricEnd(cue, lines);
        box.SetKaraokeCue(cue, end);
        box.SetNextLine(MainWindow.NextLyric(cue, lines));
        box.ShowAttached(cue.Text, gameZone ?? area);
        var attachment = FindAttachment(box);
        recentAttachments.Enqueue(attachment);
        if (recentAttachments.Count > 3)
            recentAttachments.Dequeue();
        double formationShare = DefaultFormationShare * 100 / settings.PuppetFormationSpeed;
        var slot = new Slot(cue, box, attachment, 1 - formationShare)
        {
            PaintUntil = (end ?? cue.Time) + TimeSpan.FromSeconds(1),
            PreferredCenter = NewCapsuleCenter(attachment)
        };
        box.PreviewMouseLeftButtonDown += (_, e) => BeginDrag(slot, e);
        slots.Add(slot);
    }

    public void UpdateDragTarget()
    {
        if (dragging is not null)
            return;
        Slot? target = null;
        if (slots.Count > 0 && DesktopPlacement.IsShiftDown() && DesktopPlacement.TryGetPointer(out var pointer))
            target = slots.LastOrDefault(slot => slot.CanDrag && slot.Box.TryGetBounds(out var bounds) &&
                bounds.Contains(pointer));
        if (target == dragTarget)
            return;
        dragTarget?.Box.SetAttachmentDraggable(false);
        dragTarget = target;
        dragTarget?.Box.SetAttachmentDraggable(true);
    }

    private void BeginDrag(Slot slot, MouseButtonEventArgs e)
    {
        if (dragging is not null || slot != dragTarget || !slot.CanDrag || !DesktopPlacement.IsShiftDown() ||
            !DesktopPlacement.TryGetPointer(out dragStart) || !slot.Box.TryGetBounds(out var bounds))
            return;
        e.Handled = true;
        dragging = slot;
        dragMoved = false;
        dragOffset = new Vector(bounds.Left + bounds.Width / 2d - dragStart.X,
            bounds.Top + bounds.Height / 2d - dragStart.Y);
        island.MotionFrames.Subscribe(AdvanceDrag);
    }

    private void AdvanceDrag(TimeSpan _)
    {
        if (dragging is not { } slot)
            return;
        if (!slot.CanDrag || !slots.Contains(slot))
        {
            StopDrag();
            return;
        }
        if (DesktopPlacement.TryGetPointer(out var pointer) && (dragMoved || pointer != dragStart))
        {
            dragMoved = true;
            var center = KeepCenterInWorkArea(pointer.X + (int)Math.Round(dragOffset.X),
                pointer.Y + (int)Math.Round(dragOffset.Y));
            if (slot.PreferredCenter != center)
            {
                slot.PreferredCenter = preferredCenter = center;
                Render();
            }
        }
        if (!DesktopPlacement.IsDragButtonDown())
            StopDrag();
    }

    private ScreenPoint KeepCenterInWorkArea(int x, int y) =>
        new(Math.Clamp(x, area.Left, area.Right - 1), Math.Clamp(y, area.Top, area.Bottom - 1));

    private ScreenPoint? NewCapsuleCenter(Attachment attachment) =>
        preferredCenter is { } center && area.Contains(center)
            ? KeepCenterInWorkArea(center.X + (int)Math.Round(attachment.Drift * scale * .48),
                center.Y + (int)Math.Round((attachment.Reach - 196) * scale * .52))
            : null;

    private ScreenPoint? PlacementCenter(Attachment attachment, ScreenPoint? desktopCenter)
    {
        if (gameZone is not { } zone)
            return desktopCenter;
        double vertical = (attachment.Reach - 119) / 155;
        return new ScreenPoint(zone.Left + (int)Math.Round(zone.Width * attachment.Root),
            zone.Top + (int)Math.Round(zone.Height * (.10 + vertical * .80)));
    }

    private void StopDrag()
    {
        if (dragging is not null)
            island.MotionFrames.Unsubscribe(AdvanceDrag);
        dragging = null;
        dragTarget?.Box.SetAttachmentDraggable(false);
        dragTarget = null;
    }

    public void ResetPlacement()
    {
        StopDrag();
        preferredCenter = null;
        foreach (var slot in slots.Where(slot => slot.Progress == 0))
            slot.PreferredCenter = null;
    }

    private static void UpdateCue(Slot slot, ToolLookups.SongLine cue, IReadOnlyList<ToolLookups.SongLine> lines)
    {
        if (slot.Cue == cue)
            return;
        slot.Cue = cue;
        var end = MainWindow.LyricEnd(cue, lines);
        slot.Box.SetKaraokeCue(cue, end);
        slot.PaintUntil = (end ?? cue.Time) + TimeSpan.FromSeconds(1);
        slot.PaintedPosition = null;
    }

    private Attachment FindAttachment(LyricsCapsule box)
    {
        if (!box.TryGetBounds(out var size))
            return Attachment.Randomized();
        var occupied = new List<Rect>(slots.Count);
        var roots = new List<Arm>(slots.Count + recentAttachments.Count);
        foreach (var slot in slots)
        {
            if (slot.Box.TryGetBounds(out var previous))
            {
                var arm = slot.PlannedArm ?? LayOutArm(source, area, previous, slot.Attachment, scale,
                    PlacementCenter(slot.Attachment, slot.PreferredCenter));
                occupied.Add(BoxBounds(arm, previous));
                roots.Add(arm);
            }
        }
        foreach (var recent in recentAttachments)
            roots.Add(LayOutArm(source, area, size, recent, scale));

        double rootSpacing = Math.Clamp(source.Width * .15, 13 * scale, 42 * scale);
        return Enumerable.Range(0, 36).Select(_ => Attachment.Randomized()).MinBy(attachment =>
        {
            var arm = LayOutArm(source, area, size, attachment, scale, PlacementCenter(attachment, NewCapsuleCenter(attachment)));
            Rect candidate = BoxBounds(arm, size);
            double overlap = occupied.Sum(other =>
            {
                Rect intersection = Rect.Intersect(other, candidate);
                return intersection.IsEmpty ? 0 : intersection.Width * intersection.Height;
            });
            double crowding = roots.Sum(other => other.Direction == arm.Direction
                ? Math.Max(0, rootSpacing - Math.Abs(arm.Root.X - other.Root.X))
                : 0);
            return (overlap, crowding);
        });
    }

    private void TrimHistory()
    {
        foreach (var slot in slots.Where(slot => !slot.Retiring && slot.Cue.Time <= position)
            .OrderByDescending(slot => slot.Cue.Time).Skip(settings.PuppetCapsuleLifetime))
            slot.Retiring = true;
    }

    public void Retract(bool animate)
    {
        playing = false;
        projectingClock = false;
        beatStarted = finaleStarted = 0;
        rhythmTarget = rhythm = 0;
        Refresh(animate);
    }

    internal static double GrowthAt(TimeSpan cueTime, TimeSpan position) =>
        Math.Clamp(1 - (cueTime - position) / Lead, 0, 1);

    internal static double StemGrowth(double progress, double formationStart) =>
        IslandMotion.SmoothStep(progress * 1.5 / formationStart);

    private double Target(Slot slot, bool motion) => !playing || slot.Retiring ? 0 :
        motion ? GrowthAt(slot.Cue.Time, position) : slot.Cue.Time <= position ? 1 : 0;

    private bool NeedsFrame(Slot slot) =>
        slot.Progress != Target(slot, motion: true) ||
        playing && !slot.Retiring && (position < slot.PaintUntil ||
            slot.PaintedPosition is not { } painted || painted < slot.PaintUntil);

    private void Refresh(bool animate = true, bool renderImmediately = true)
    {
        bool motion = animate && IslandMotion.Duration(this, 1) > TimeSpan.Zero;
        if (!motion)
            foreach (var slot in slots)
                slot.Progress = Target(slot, motion: false);
        bool pending = motion && (slots.Any(NeedsFrame) || EffectsMoving);
        if (pending && !updating)
        {
            updating = true;
            island.MotionFrames.Subscribe(Advance);
        }
        else if (!pending)
            StopAnimation();
        if (renderImmediately || !motion || slots.Count == 0)
            Render(motion);
    }

    private void Advance(TimeSpan now)
    {
        double elapsed = previousFrame is { } previous ? Math.Clamp((now - previous).TotalMilliseconds, 0, 34) : 0;
        previousFrame = now;
        TimeSpan before = position;
        if (playing)
        {
            var playback = projectingClock ? ProjectedPosition(Stopwatch.GetTimestamp()) : playbackPosition();
            if (playback > position)
                position = playback;
            PaintWords();
            if (IsLyricFinished)
                RetireFinishedLyrics();
        }
        bool redraw = false;
        bool effects = EffectsMoving;
        if (effects)
        {
            rhythm += (rhythmTarget - rhythm) * (1 - Math.Exp(-elapsed / 315));
            if (Age(effectFrame) >= (island.FullscreenEffectsReduced ? .046 : .030))
            {
                effectFrame = Stopwatch.GetTimestamp();
                redraw = true;
            }
        }
        bool clearEffects = !effects && effectFrame != 0;
        if (clearEffects)
            effectFrame = 0;
        foreach (var slot in slots)
        {
            double target = Target(slot, motion: true);
            if (slot.Progress == target)
            {
                redraw |= before != position && before < slot.Cue.Time + TimeSpan.FromMilliseconds(240) &&
                    position >= slot.Cue.Time;
                continue;
            }
            double duration = target > slot.Progress
                ? IslandMotion.Duration(this, 440).TotalMilliseconds
                : Lead.TotalMilliseconds;
            double delta = duration > 0 ? elapsed / duration : 1;
            slot.Progress += Math.Clamp(target - slot.Progress, -delta, delta);
            redraw = true;
        }
        if (!slots.Any(NeedsFrame) && !effects)
            StopAnimation();
        if (redraw || clearEffects)
            Render(motion: true);
    }

    private void StopAnimation()
    {
        if (updating)
            island.MotionFrames.Unsubscribe(Advance);
        updating = false;
        previousFrame = null;
    }

    public void Dismiss()
    {
        if (!closed)
            Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        Clear();
        base.OnClosed(e);
    }

    private void Clear()
    {
        StopDrag();
        StopAnimation();
        foreach (var slot in slots)
            slot.Box.Dismiss();
        slots.Clear();
        activeCue = null;
        pendingSeek = null;
        projectingClock = false;
        lastWordFrame = 0;
        beatStarted = finaleStarted = effectFrame = 0;
        rhythmTarget = rhythm = 0;
        finaleSlot = null;
    }

    private void BeginTrackTransition()
    {
        foreach (var slot in slots)
        {
            if (slot.DetachedPosition is not null)
                continue;
            slot.DetachedPosition = position;
            slot.DetachedRhythm = rhythm;
            slot.Retiring = true;
        }
        activeCue = null;
        pendingSeek = null;
        projectingClock = false;
        lastWordFrame = 0;
        beatStarted = 0;
        rhythmTarget = rhythm = 0;
    }

    private void Render() => Render(IslandMotion.Duration(this, 1) > TimeSpan.Zero);

    private void Render(bool motion, bool preservePlacement = false)
    {
        if (closed || source.Width <= 0 || area.Width <= 0 || (slots.Count == 0 && !IsVisible))
            return;
        var arms = new List<Arm>(slots.Count);
        var reserved = new List<Rect>(slots.Count + 1) { new(source.Left, source.Top, source.Width, source.Height) };
        if (gameZone is null)
            reserved.Add(AimZone(area, scale));
        var shown = new List<Rect>(reserved);
        double gap = Math.Ceiling(8 * scale);
        double beatAge = motion ? Age(beatStarted) : double.PositiveInfinity;
        double finaleAge = motion ? Age(finaleStarted) : double.PositiveInfinity;
        double bendScale = motion ? (island.FullscreenEffectsReduced ? 7 : 17) * scale : 0;
        Rect frame = Rect.Empty;
        for (int index = 0; index < slots.Count; index++)
        {
            var slot = slots[index];
            if (!slot.Box.TryGetBounds(out var box))
                continue;
            double progress = StemGrowth(slot.Progress, slot.FormationStart);
            if (progress <= 0)
            {
                slot.CanDrag = false;
                if (slot == dragTarget)
                    StopDrag();
                if (slot.Retiring)
                {
                    slot.Box.Dismiss();
                    slots.RemoveAt(index--);
                }
                else
                    slot.Box.PlaceAttached(new ScreenPoint(box.Left, box.Top), 0, 0, fromAbove: true);
                continue;
            }
            var center = PlacementCenter(slot.Attachment, slot.PreferredCenter);
            var natural = LayOutArm(source, area, box, slot.Attachment, scale, center);
            var key = (natural, area, box.Width, box.Height);
            bool placementChanged = slot.PlannedArm is { } plan
                ? !Fits(BoxBounds(plan, box), reserved, gap)
                : slot.BlockedBy is null || !slot.BlockedBy.SequenceEqual(reserved);
            if (slot.PlacementKey is not { } previousKey || !previousKey.Equals(key) || placementChanged)
            {
                bool keepTip = preservePlacement && dragging != slot && !placementChanged &&
                    slot.PlannedArm is { } existing &&
                    (existing.Direction > 0 ? existing.Tip.Y >= source.Bottom : existing.Tip.Y <= source.Top);
                slot.PlacementKey = key;
                slot.PlannedArm = keepTip && slot.PlannedArm is { } attached
                    ? ReanchorArm(attached, source, scale)
                    : PlanArm(natural, box, reserved, gap);
                if (slot.PlannedArm is null && gameZone is null)
                {
                    double room = natural.Direction > 0 ? source.Top - area.Top - box.Height
                        : area.Bottom - source.Bottom - box.Height;
                    if (room > 24 * scale)
                    {
                        var alternate = LayOutArm(source, area, box, slot.Attachment with
                        {
                            PreferAbove = natural.Direction > 0,
                            Reach = Math.Min(slot.Attachment.Reach, room / scale)
                        }, scale, center, preferAttachmentSide: true);
                        slot.PlannedArm = PlanArm(alternate, box, reserved, gap);
                    }
                }
                slot.BlockedBy = slot.PlannedArm is null ? reserved.ToArray() : null;
            }
            if (gameZone is not null && slot.PlannedArm is null)
            {
                slot.CanDrag = false;
                slot.Box.PlaceAttached(new ScreenPoint(box.Left, box.Top), 0, 0, fromAbove: true);
                continue;
            }
            var full = slot.PlannedArm ?? natural;
            if (slot.PlannedArm is not null)
                reserved.Add(BoxBounds(full, box));
            frame.Union(full.Root);
            frame.Union(full.Bend1);
            frame.Union(full.Bend2);
            frame.Union(full.Tip);
            double bend = slot.DetachedPosition is null ? rhythm : slot.DetachedRhythm;
            double spread = Math.CopySign(bend * bendScale, slot.Attachment.Drift);
            var arm = Extend(full with
            {
                Bend1 = full.Bend1 + new Vector(spread, 0),
                Bend2 = full.Bend2 + new Vector(spread * .70, 0)
            }, progress);
            double formation = Math.Clamp((slot.Progress - slot.FormationStart) / (1 - slot.FormationStart), 0, 1);
            var placement = BoxBounds(arm, box);
            double inletX = Math.Clamp((arm.Tip.X - placement.X) / Math.Max(1, placement.Width), .06, .94);
            bool fromAbove = arm.Direction > 0;
            double inset = fromAbove ? 0 : slot.Box.AttachedBottomInset;
            formation = slot.PlannedArm is null ? 0 : FitFormation(placement, formation, fromAbove, inletX, inset, shown, gap);
            if (formation > 0)
                shown.Add(VisibleBounds(placement, formation, fromAbove, inletX, inset, scale));
            double neckStart = slot.FormationStart - .05;
            double neck = IslandMotion.SmoothStep((slot.Progress - neckStart) / (1 - neckStart));
            arm = arm with { TipRadius = 1.8 + neck * 9.2 };
            bool finale = slot == finaleSlot && finaleAge < FinaleDuration;
            if (finale)
                arm = arm with { PulseAt = 1 - finaleAge / FinaleDuration, PulseStrength = .75 * (1 - finaleAge / FinaleDuration) };
            else if (!slot.Retiring && SameCue(activeCue, slot.Cue) && formation >= .98 && beatAge < PulseDuration)
                arm = arm with { PulseAt = beatAge / PulseDuration, PulseStrength = beatStrength *
                    IslandMotion.SmoothStep(beatAge / .08) * IslandMotion.SmoothStep((PulseDuration - beatAge) / .10) };
            arms.Add(arm);

            double text = ((slot.DetachedPosition ?? position) - slot.Cue.Time).TotalMilliseconds;
            double textOpacity = motion ? IslandMotion.SmoothStep(text / 240) : text >= 0 ? 1 : 0;
            slot.CanDrag = gameZone is null && formation >= LyricRegrowth.Settled && textOpacity > 0;
            slot.Box.PlaceAttached(new ScreenPoint((int)placement.X, (int)placement.Y),
                formation, textOpacity, fromAbove, inletX);
            double impact = !slot.Retiring && SameCue(activeCue, slot.Cue) && formation >= .98 &&
                beatAge >= PulseDuration - .07 && beatAge < PulseDuration + .16
                ? Math.Sin(Math.PI * (beatAge - PulseDuration + .07) / .23) * beatStrength : 0;
            slot.Box.SetAttachedMusicEdge(impact);
        }

        if (arms.Count == 0)
        {
            surface.Display([], viewport);
            if (IsVisible)
                Hide();
            return;
        }
        // Keep the same layered window while arms are added or removed.
        int bleed = (int)Math.Ceiling(22 * scale);
        var needed = new ScreenRectangle { Left = (int)Math.Floor(frame.Left) - bleed, Top = (int)Math.Floor(frame.Top) - bleed,
            Right = (int)Math.Ceiling(frame.Right) + bleed, Bottom = (int)Math.Ceiling(frame.Bottom) + bleed };
        var bounds = ReserveViewport(needed);
        surface.Display(arms, bounds, island.LyricAfterglowColor);
        bool opening = !IsVisible;
        if (opening)
            Show();
        if (opening || !viewport.Equals(bounds))
        {
            DesktopPlacement.PlaceOverlay(handle, new WindowInteropHelper(island).Handle, bounds);
            viewport = bounds;
            viewportArea = area;
        }
    }

    internal static Rect AimZone(ScreenRectangle area, double scale)
    {
        double radius = Math.Min(108 * scale, Math.Min(area.Width, area.Height) * .12);
        return new Rect(area.Left + area.Width / 2d - radius, area.Top + area.Height / 2d - radius,
            radius * 2, radius * 2);
    }

    private Arm? PlanArm(Arm preferred, ScreenRectangle box, IReadOnlyList<Rect> occupied, double gap)
    {
        var preferredBox = BoxBounds(preferred, box);
        var space = gameZone ?? area;
        int top = gameZone is not null || preferred.Direction < 0 ? space.Top : Math.Max(space.Top, source.Bottom);
        int bottom = gameZone is not null || preferred.Direction > 0 ? space.Bottom : Math.Min(space.Bottom, source.Top);
        if (bottom <= top)
            return null;
        var workspace = new Rect(space.Left, top, space.Width, bottom - top);
        double maxShift = gameZone is not null ? double.PositiveInfinity : PlacementShift * scale;
        var target = FindClearPlacement(preferredBox, workspace, occupied, gap, maxShift);
        if (target is not { } placement)
            return null;
        if (placement == preferredBox)
            return preferred;
        var tip = new Point(placement.X + box.Width / 2d,
            placement.Y + (preferred.Direction > 0 ? 2 * scale : box.Height - 6 * scale));
        return ReanchorArm(preferred with { Tip = tip, Bend2 = preferred.Bend2 + (tip - preferred.Tip) * .82 },
            source, scale);
    }

    internal static Rect? FindClearPlacement(Rect preferred, Rect workspace, IReadOnlyList<Rect> occupied,
        double gap, double maxShift)
    {
        if (workspace.Contains(preferred) && Fits(preferred, occupied, gap))
            return preferred;
        double maxX = workspace.Right - preferred.Width;
        double maxY = workspace.Bottom - preferred.Height;
        if (maxX < workspace.Left || maxY < workspace.Top)
            return null;

        var xs = new List<double> { preferred.X, workspace.Left, maxX };
        var ys = new List<double> { preferred.Y, workspace.Top, maxY };
        foreach (var obstacle in occupied)
        {
            xs.Add(obstacle.Left - preferred.Width - gap - 1);
            xs.Add(obstacle.Right + gap + 1);
            ys.Add(obstacle.Top - preferred.Height - gap - 1);
            ys.Add(obstacle.Bottom + gap + 1);
        }
        Rect? best = null;
        double distance = maxShift * maxShift;
        foreach (double x in xs)
        foreach (double y in ys)
        {
            var offset = new Point(x, y) - preferred.Location;
            if (offset.LengthSquared > distance)
                continue;
            var candidate = new Rect(x, y, preferred.Width, preferred.Height);
            if (!workspace.Contains(candidate) || !Fits(candidate, occupied, gap))
                continue;
            best = candidate;
            distance = offset.LengthSquared;
        }
        return best;
    }

    private static bool Fits(Rect candidate, IReadOnlyList<Rect> occupied, double gap)
    {
        candidate.Inflate(gap, gap);
        return !occupied.Any(candidate.IntersectsWith);
    }

    private double FitFormation(Rect placement, double formation, bool fromAbove, double inletX, double inset,
        IReadOnlyList<Rect> occupied, double gap)
    {
        if (formation <= 0 || Fits(VisibleBounds(placement, formation, fromAbove, inletX, inset, scale), occupied, gap))
            return formation;
        if (!Fits(VisibleBounds(placement, 0, fromAbove, inletX, inset, scale), occupied, gap))
            return 0;
        double minimum = 0;
        double maximum = formation;
        for (int i = 0; i < 6; i++)
        {
            double middle = (minimum + maximum) / 2;
            if (Fits(VisibleBounds(placement, middle, fromAbove, inletX, inset, scale), occupied, gap))
                minimum = middle;
            else
                maximum = middle;
        }
        return minimum;
    }

    private static Rect VisibleBounds(Rect placement, double formation, bool fromAbove, double inletX,
        double inset, double scale)
    {
        if (formation >= LyricRegrowth.Settled)
            return placement;
        var size = new Size(placement.Width / scale, Math.Max(1, placement.Height / scale - inset));
        var envelope = LyricRegrowth.Envelope(size, formation, inletX, fromAbove);
        return new Rect(placement.X + envelope.X * scale, placement.Y + envelope.Y * scale,
            envelope.Width * scale, envelope.Height * scale);
    }

    private ScreenRectangle ReserveViewport(ScreenRectangle needed)
    {
        if (viewportArea.Equals(area) && viewport.Left <= needed.Left && viewport.Top <= needed.Top &&
            viewport.Right >= needed.Right && viewport.Bottom >= needed.Bottom)
            return viewport;

        int sides = (int)Math.Ceiling((214 + PlacementShift) * scale);
        int reach = (int)Math.Ceiling((312 + PlacementShift) * scale);
        return new ScreenRectangle
        {
            Left = Math.Min(needed.Left, Math.Max(area.Left, source.Left - sides)),
            Top = Math.Min(needed.Top, Math.Max(area.Top, source.Top - reach)),
            Right = Math.Max(needed.Right, Math.Min(area.Right, source.Right + sides)),
            Bottom = Math.Max(needed.Bottom, Math.Min(area.Bottom, source.Bottom + reach))
        };
    }

    private Rect BoxBounds(Arm arm, ScreenRectangle box)
    {
        int left = (int)Math.Round(arm.Tip.X - box.Width / 2d);
        int top = (int)Math.Round(arm.Tip.Y + (arm.Direction > 0 ? -2 * scale : -box.Height + 6 * scale));
        var origin = area.KeepInside(new ScreenPoint(left, top), box);
        return new Rect(origin.X, origin.Y, box.Width, box.Height);
    }

    internal static Arm LayOutArm(ScreenRectangle source, ScreenRectangle area, ScreenRectangle box,
        Attachment attachment, double scale, ScreenPoint? preferredCenter = null, bool preferAttachmentSide = false)
    {
        if (preferredCenter is { } point && !area.Contains(point))
            preferredCenter = null;
        double runway = attachment.Reach * scale;
        double below = area.Bottom - source.Bottom - box.Height;
        double above = source.Top - area.Top - box.Height;
        bool preferAbove = preferredCenter is { } center && !preferAttachmentSide
            ? center.Y < source.Top + source.Height / 2d : attachment.PreferAbove;
        double preferred = preferAbove ? above : below;
        double opposite = preferAbove ? below : above;
        double requiredSpace = preferredCenter is null ? runway : 6 * scale;
        bool usePreferred = preferred >= requiredSpace || preferred >= opposite;
        int direction = usePreferred == preferAbove ? -1 : 1;
        double space = direction > 0 ? below : above;
        double available = Math.Max(0, space - 6 * scale);
        double rootX = source.Left + source.Width * attachment.Root;
        double rootY = direction > 0 ? source.Bottom - 3 * scale : source.Top + 3 * scale;
        double halfBox = box.Width / 2d;
        double minX = area.Left + Math.Min(halfBox, 14 * scale);
        double maxX = area.Right - Math.Min(halfBox, 14 * scale);
        double targetX = Math.Clamp(preferredCenter?.X ?? rootX + attachment.Drift * scale, minX, Math.Max(minX, maxX));
        double length = Math.Min(available, runway);
        if (preferredCenter is { } target)
        {
            double tipAtCenter = target.Y + (direction > 0 ? 2 * scale : box.Height - 6 * scale) - box.Height / 2d;
            length = Math.Clamp((tipAtCenter - rootY) * direction - 3 * scale, 0, available);
        }
        double tipY = rootY + direction * (length + 3 * scale);
        // S-shaped spine grows out perpendicular to the island and meets the lyric box from its edge.
        double sweep = Math.CopySign(Math.Min(attachment.Bend * scale, Math.Abs(targetX - rootX) * .65), targetX - rootX);
        return new Arm(new Point(rootX, rootY),
            new Point(rootX - sweep, rootY + direction * length * .43),
            new Point(targetX + sweep, tipY - direction * length * .37),
            new Point(targetX, tipY), direction, RootOffset: attachment.Root);
    }

    internal static Arm Extend(Arm arm, double amount)
    {
        static Point Lerp(Point a, Point b, double t) => a + (b - a) * t;
        var first = Lerp(arm.Root, arm.Bend1, amount);
        var middle = Lerp(arm.Bend1, arm.Bend2, amount);
        var last = Lerp(arm.Bend2, arm.Tip, amount);
        var bend = Lerp(first, middle, amount);
        return arm with { Bend1 = first, Bend2 = bend, Tip = Lerp(bend, Lerp(middle, last, amount), amount) };
    }

    internal static Arm ReanchorArm(Arm arm, ScreenRectangle source, double scale)
    {
        double x = source.Left + source.Width * arm.RootOffset;
        double y = arm.Direction > 0 ? source.Bottom - 3 * scale : source.Top + 3 * scale;
        double length = Math.Max(0, (arm.Tip.Y - y) * arm.Direction);
        return arm with
        {
            Root = new Point(x, y),
            Bend1 = new Point(arm.Bend1.X + x - arm.Root.X, y + arm.Direction * length * .43),
            Bend2 = new Point(arm.Bend2.X, arm.Tip.Y - arm.Direction * length * .37)
        };
    }

    private sealed class ArmSurface : FrameworkElement
    {
        private IReadOnlyList<Arm> arms = [];
        private ScreenRectangle origin;
        private Color pulseTint;
        private ScreenRectangle islandBounds;
        private double islandRadius;

        public SolidColorBrush Fill { get; set; } = Brushes.Black;
        public LinearGradientBrush? IslandGradient { get; set; }

        public void Display(IReadOnlyList<Arm> next, ScreenRectangle bounds, Color tint = default)
        {
            bool moved = !origin.Equals(bounds);
            if (!moved && pulseTint == tint && arms.SequenceEqual(next))
                return;
            bool wasEmpty = arms.Count == 0;
            arms = next;
            origin = bounds;
            pulseTint = tint;
            if (moved || wasEmpty)
                UpdateOcclusion();
            InvalidateVisual();
        }

        public void SetOcclusion(ScreenRectangle bounds, double radius)
        {
            if (islandBounds.Equals(bounds) && islandRadius == radius)
                return;
            islandBounds = bounds;
            islandRadius = radius;
            UpdateOcclusion();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            UpdateOcclusion();
        }

        private void UpdateOcclusion()
        {
            if (arms.Count == 0 || origin.Width <= 0 || origin.Height <= 0 ||
                islandBounds.Width <= 0 || islandBounds.Height <= 0)
                return;
            var dpi = VisualTreeHelper.GetDpi(this);
            var viewport = new Rect(0, 0, origin.Width / dpi.DpiScaleX, origin.Height / dpi.DpiScaleY);
            var box = new Rect((islandBounds.Left - origin.Left) / dpi.DpiScaleX,
                (islandBounds.Top - origin.Top) / dpi.DpiScaleY, islandBounds.Width / dpi.DpiScaleX,
                islandBounds.Height / dpi.DpiScaleY);
            double radiusX = Math.Min(islandRadius / dpi.DpiScaleX, box.Width / 2);
            double radiusY = Math.Min(islandRadius / dpi.DpiScaleY, box.Height / 2);
            var mask = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(viewport),
                new RectangleGeometry(box, radiusX, radiusY));
            mask.Freeze();
            Clip = mask;
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            Point Local(Point screen) => new((screen.X - origin.Left) / dpi.DpiScaleX, (screen.Y - origin.Top) / dpi.DpiScaleY);
            foreach (var arm in arms)
            {
                var root = Local(arm.Root);
                var bend1 = Local(arm.Bend1);
                var bend2 = Local(arm.Bend2);
                var tip = Local(arm.Tip);
                double radius = Math.Min(7, (tip - root).Length * .21);
                var wide = new Vector(radius, 0);
                var narrow = new Vector(Math.Min(arm.TipRadius, (tip - root).Length * .16), 0);
                var shape = new StreamGeometry();
                using (var path = shape.Open())
                {
                    path.BeginFigure(root + wide, true, true);
                    path.BezierTo(bend1 + wide * .70, bend2 + narrow * 1.6, tip + narrow, true, true);
                    path.QuadraticBezierTo(tip + new Vector(0, arm.Direction * 3), tip - narrow, true, true);
                    path.BezierTo(bend2 - narrow * 1.75, bend1 - wide * .82, root - wide, true, true);
                }
                drawing.DrawGeometry(ArmFill(root, tip, arm.RootOffset), null, shape);
                if (arm.PulseStrength > .025)
                    DrawPulse(drawing, root, bend1, bend2, tip, arm.PulseAt, arm.PulseStrength, pulseTint);
            }
        }

        private Brush ArmFill(Point root, Point tip, double offset)
        {
            var direction = tip - root;
            double distance = direction.Length;
            if (IslandGradient is not { } gradient || distance < .01)
                return Fill;

            var stops = gradient.GradientStops;
            Color color = stops[0].Color;
            for (int index = 1; index < stops.Count; index++)
            {
                var from = stops[index - 1];
                var to = stops[index];
                color = to.Color;
                if (offset > to.Offset)
                    continue;
                double fraction = Math.Clamp((offset - from.Offset) / (to.Offset - from.Offset), 0, 1);
                byte Mix(byte start, byte end) => (byte)Math.Round(start + (end - start) * fraction);
                color = Color.FromRgb(Mix(from.Color.R, to.Color.R), Mix(from.Color.G, to.Color.G),
                    Mix(from.Color.B, to.Color.B));
                break;
            }
            // Let a short, just-growing arm retain the shell color as it emerges.
            double fadeLength = Math.Clamp(distance * .55, 28, 80);
            return new LinearGradientBrush(color, Fill.Color, root, root + direction * (fadeLength / distance))
            {
                MappingMode = BrushMappingMode.Absolute
            };
        }

        private static void DrawPulse(DrawingContext drawing, Point root, Point left, Point right, Point tip,
            double progress, double strength, Color tint)
        {
            Point At(double t)
            {
                double u = 1 - t;
                return (Point)((Vector)root * (u * u * u) + (Vector)left * (3 * u * u * t) +
                    (Vector)right * (3 * u * t * t) + (Vector)tip * (t * t * t));
            }
            for (int step = 0; step < 7; step++)
            {
                double t = progress + (step - 3) * .019;
                double from = Math.Clamp(t, 0, 1);
                double to = Math.Clamp(t + .021, 0, 1);
                if (from == to)
                    continue;
                double fade = 1 - Math.Abs(step - 3) / 4d;
                var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Min(220, 220 * fade * strength), tint.R, tint.G, tint.B));
                var pen = new Pen(brush, .9 + 1.4 * fade);
                drawing.DrawLine(pen, At(from), At(to));
            }
        }
    }
}
