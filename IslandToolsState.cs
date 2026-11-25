using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;

namespace Island;

internal sealed class IslandToolsState
{
    private static readonly string StatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FloatingIsland", "tools.json");

    internal sealed record Reminder(string Title, DateTimeOffset Due);
    internal sealed record Saved(string Note, List<string> Files, List<Reminder> Reminders, DateTimeOffset? TimerEnd,
        string? City, bool Hotkey = false, bool DownloadAlerts = false, TimeSpan? TimerDuration = null, TimeSpan? PausedTimer = null);
    internal readonly record struct TimerReading(TimeSpan Remaining, TimeSpan Duration, bool Paused)
    {
        public double Progress => Duration > TimeSpan.Zero ? Math.Clamp(Remaining / Duration, 0, 1) : 0;
        public string Label
        {
            get
            {
                var seconds = (long)Math.Ceiling(Remaining.TotalSeconds);
                return seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" :
                    $"{seconds / 60:00}:{seconds % 60:00}";
            }
        }
    }

    public static string DownloadsFolder { get; } = DesktopPlacement.FindKnownDownloads() ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public Saved State { get; private set; } = Load();
    public ObservableCollection<string> ClipboardHistory { get; } = [];
    public bool TrackClipboard { get; set; }
    public event Action? Changed;
    public event Action<string>? Completed;
    public event Action? TimerCompleted;

    public void Update(Saved next)
    {
        if (State == next)
            return;
        State = next;
        Save();
        Changed?.Invoke();
    }

    public void ReadClipboard()
    {
        if (!TrackClipboard)
            return;
        try
        {
            string text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 16000 || ClipboardHistory.FirstOrDefault() == text)
                return;
            ClipboardHistory.Remove(text);
            ClipboardHistory.Insert(0, text);
            if (ClipboardHistory.Count > 25)
                ClipboardHistory.RemoveAt(25);
        }
        catch (ExternalException)
        {
            // The application that owns the clipboard may still have it open.
        }
    }

    public void Tick(DateTimeOffset now)
    {
        var due = State.Reminders.Where(reminder => reminder.Due <= now).ToList();
        bool timerFinished = State.TimerEnd is { } end && end <= now;
        if (!timerFinished && due.Count == 0)
            return;

        Update(State with
        {
            TimerEnd = timerFinished ? null : State.TimerEnd,
            TimerDuration = timerFinished ? null : State.TimerDuration,
            Reminders = State.Reminders.Except(due).ToList()
        });
        if (timerFinished)
        {
            TimerCompleted?.Invoke();
            Completed?.Invoke("Таймер завершён");
        }
        foreach (var reminder in due)
            Completed?.Invoke(reminder.Title);
    }

    public void StartTimer(TimeSpan duration, DateTimeOffset now)
    {
        Update(State with { TimerEnd = now + duration, TimerDuration = duration, PausedTimer = null });
    }

    public void CancelTimer() => Update(State with { TimerEnd = null, TimerDuration = null, PausedTimer = null });

    public void ToggleTimerPause(DateTimeOffset now)
    {
        if (TimerAt(now) is not { } timer || timer.Remaining == TimeSpan.Zero)
            return;
        Update(timer.Paused
            ? State with { TimerEnd = now + timer.Remaining, PausedTimer = null }
            : State with { TimerEnd = null, PausedTimer = timer.Remaining });
    }

    public void AddTimerMinute(DateTimeOffset now)
    {
        if (TimerAt(now) is not { } timer || timer.Remaining == TimeSpan.Zero)
            return;
        var increase = TimeSpan.FromDays(1) - timer.Remaining;
        if (increase <= TimeSpan.Zero)
            return;
        if (increase > TimeSpan.FromMinutes(1))
            increase = TimeSpan.FromMinutes(1);
        var remaining = timer.Remaining + increase;
        Update(State with
        {
            TimerEnd = timer.Paused ? null : now + remaining,
            PausedTimer = timer.Paused ? remaining : null,
            TimerDuration = timer.Duration + increase
        });
    }

    public TimerReading? TimerAt(DateTimeOffset now)
    {
        var remaining = State.PausedTimer ?? (State.TimerEnd - now);
        if (remaining is not { } time)
            return null;
        time = time < TimeSpan.Zero ? TimeSpan.Zero : time;
        return new(time, State.TimerDuration ?? time, State.PausedTimer is not null);
    }

    private static Saved Load()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(StatePath)) ?? new("", [], [], null, null);
            if (saved.TimerDuration is null && saved.TimerEnd is { } end)
                saved = saved with { TimerDuration = end - DateTimeOffset.Now };
            return saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new("", [], [], null, null);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            string temporary = StatePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(State));
            File.Move(temporary, StatePath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(error.Message);
        }
    }
}
