using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Island;

public partial class AudioMixerPanel : UserControl
{
    private readonly ObservableCollection<VolumeRow> rows = [];
    private readonly Dictionary<string, int> pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer poll = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(80) };
    private bool active;
    private bool reading;
    private long lastRead;

    public AudioMixerPanel()
    {
        InitializeComponent();
        Sessions.ItemsSource = rows;
        poll.Tick += (_, _) => _ = RefreshAsync();
    }

    internal void SetActive(bool show)
    {
        if (active == show)
            return;
        active = show;
        if (show)
        {
            lastRead = 0;
            poll.Start();
        }
        else
        {
            poll.Stop();
        }
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (reading || (!active && pending.Count == 0) ||
            (pending.Count == 0 && lastRead != 0 && Stopwatch.GetElapsedTime(lastRead).TotalMilliseconds < 800))
            return;

        var changes = new Dictionary<string, int>(pending, StringComparer.OrdinalIgnoreCase);
        pending.Clear();
        reading = true;
        try
        {
            var current = await Task.Run(() => WindowsAudioMixer.Read(changes));
            if (active)
                Display(current);
        }
        finally
        {
            lastRead = Stopwatch.GetTimestamp();
            reading = false;
            if (!active && pending.Count > 0 && !Dispatcher.HasShutdownStarted)
                _ = RefreshAsync();
        }
    }

    private void Display(WindowsAudioMixer.AppVolume[] current)
    {
        if (IsMouseCaptureWithin)
            return;

        for (int i = rows.Count - 1; i >= 0; i--)
            if (!pending.ContainsKey(rows[i].Key) && !current.Any(app => SameKey(app.Key, rows[i].Key)))
                rows.RemoveAt(i);
        foreach (var app in current)
        {
            var row = rows.FirstOrDefault(item => SameKey(item.Key, app.Key));
            if (row is null)
            {
                row = new VolumeRow(app, (key, value) => pending[key] = value);
                rows.Add(row);
            }
            else if (!pending.ContainsKey(app.Key))
            {
                row.SetPercent(app.Percent);
            }
        }
        Status.Text = "Нет приложений со звуком";
        Status.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        VolumeList.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool SameKey(string left, string right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);

    private sealed class VolumeRow(WindowsAudioMixer.AppVolume app, Action<string, int> changed) : INotifyPropertyChanged
    {
        private int percent = app.Percent;

        public string Key { get; } = app.Key;
        public string Name { get; } = app.Name;
        public int Percent
        {
            get => percent;
            set
            {
                if (SetPercent(value))
                    changed(Key, value);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool SetPercent(int value)
        {
            if (percent == value)
                return false;
            percent = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Percent)));
            return true;
        }
    }
}
