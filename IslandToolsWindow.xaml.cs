using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Island;

public partial class IslandToolsWindow : UserControl, IDisposable
{
    private sealed record Command(string Title, Action Run, string? Tool = null);
    private readonly MainWindow island;
    private readonly IslandToolsState state;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer saveNote = new() { Interval = TimeSpan.FromMilliseconds(550) };
    private IslandSettings appearance = new();
    private bool selectingScreen;
    private TabItem? previousTab;
    internal bool SelectingScreen => selectingScreen;

    internal IslandToolsWindow(MainWindow island, IslandToolsState state)
    {
        this.island = island;
        this.state = state;
        InitializeComponent();
        Notes.Text = state.State.Note;
        City.Text = state.State.City ?? "";
        Hotkey.IsChecked = state.State.Hotkey;
        DownloadAlerts.IsChecked = state.State.DownloadAlerts;
        ClipboardEnabled.IsChecked = state.TrackClipboard;
        History.ItemsSource = state.ClipboardHistory;
        saveNote.Tick += (_, _) => SaveNote();
        refresh.Tick += (_, _) => RefreshLiveData();
        state.Changed += UpdateLists;
        Loaded += (_, _) => { UpdateLists(); UpdateHeading(Tabs, null); RefreshLiveData(); refresh.Start(); };
    }

    public void Dispose()
    {
        refresh.Stop();
        saveNote.Stop();
        SaveNote();
        state.Changed -= UpdateLists;
    }

    internal void ShowStatus(string message) => Status.Text = message;

    internal void FocusSearch()
    {
        if (!appearance.IsToolVisible("search"))
            return;
        Tabs.SelectedItem = SearchTab;
        Query.Focus();
        Query.SelectAll();
    }

    internal void SelectSection(string section)
    {
        if (!appearance.IsToolVisible(section))
            return;
        Tabs.SelectedItem = section switch
        {
            "clipboard" => ClipboardTab,
            "notes" => NotesTab,
            "timer" => TimerTab,
            "screen" => ScreenTab,
            "lyrics" => LyricsTab,
            "weather" => WeatherTab,
            "system" => SystemTab,
            _ => SearchTab
        };
        if (section == "notes")
            Notes.Focus();
    }

    internal void ApplySettings(IslandSettings settings, bool starting = false)
    {
        appearance = settings;
        IslandPalette.Apply(Resources, settings);
        bool across = settings.PanelNavigation == "top";
        Tabs.TabStripPlacement = across ? Dock.Top : Dock.Left;
        Tabs.ItemsPanel = (ItemsPanelTemplate)Resources[across ? "TopTabs" : "SidebarTabs"];
        Resources["PanelNavWidth"] = across ? double.NaN : 133d;
        Resources["PanelNavMargin"] = across ? new Thickness(0, 0, 0, 9) : new Thickness(0, 0, 10, 0);
        var selected = Tabs.SelectedItem as TabItem;
        var current = Tabs.Items.OfType<TabItem>().ToArray();
        var ordered = settings.ToolOrder.Select(id => current.First(tab => Equals(tab.Tag, id))).ToArray();
        if (!current.SequenceEqual(ordered))
        {
            Tabs.Items.Clear();
            foreach (var tab in ordered)
                Tabs.Items.Add(tab);
        }
        foreach (var tab in Tabs.Items.OfType<TabItem>())
            tab.Visibility = settings.IsToolVisible((string)tab.Tag) ? Visibility.Visible : Visibility.Collapsed;
        if (starting)
            selected = ordered.FirstOrDefault(tab => Equals(tab.Tag, settings.PanelStart));
        Tabs.SelectedItem = selected is { Visibility: Visibility.Visible } ? selected :
            ordered.FirstOrDefault(tab => tab.Visibility == Visibility.Visible);
        if (Tabs.SelectedItem is null)
        {
            island.CloseTools();
            return;
        }
        UpdateSearch(this, null);
        UpdateHeading(Tabs, null);
        if (IslandMotion.Duration(this, 220) == TimeSpan.Zero &&
            Tabs.Template?.FindName("PART_SelectedContentHost", Tabs) is ContentPresenter content)
        {
            content.BeginAnimation(OpacityProperty, null);
            content.RenderTransform = Transform.Identity;
        }
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            island.CloseTools();
            e.Handled = true;
        }
    }

    private void CloseClicked(object sender, RoutedEventArgs e) => island.CloseTools();
    private void OpenIslandSettings(object sender, RoutedEventArgs e) => island.LaunchSettings();

    private void UpdateHeading(object sender, SelectionChangedEventArgs? e)
    {
        if ((e is not null && e.Source != Tabs) || Tabs?.Template is not { } template)
            return;

        var selected = Tabs.SelectedItem as TabItem;
        if (template.FindName("PanelTitle", Tabs) is TextBlock title)
            title.Text = selected?.Header?.ToString() ?? "";
        if (selected is null || selected == previousTab)
            return;

        bool switched = previousTab is not null && e is not null && IsVisible;
        previousTab = selected;
        var duration = IslandMotion.Duration(this, 220);
        if (!switched || duration == TimeSpan.Zero ||
            template.FindName("PART_SelectedContentHost", Tabs) is not ContentPresenter content)
            return;
        var offset = new TranslateTransform();
        content.RenderTransform = offset;
        content.BeginAnimation(OpacityProperty, IslandMotion.Ease(.55, 1, duration, bothEnds: true));
        offset.BeginAnimation(TranslateTransform.YProperty, IslandMotion.Ease(5, 0, duration, bothEnds: true));
    }

    private void UpdateLists()
    {
        Reminders.ItemsSource = state.State.Reminders.OrderBy(reminder => reminder.Due)
            .Select(reminder => new Command($"{reminder.Due.ToLocalTime():HH:mm} · {reminder.Title}",
                () => state.Update(state.State with { Reminders = state.State.Reminders.Where(item => item != reminder).ToList() })))
            .ToList();
        UpdateSearch(this, null);
    }

    private void UpdateSearch(object sender, TextChangedEventArgs? e)
    {
        if (Results is null || Query is null)
            return;
        var commands = new List<Command>
        {
            new("Заметки", () => SelectSection("notes"), "notes"),
            new("История буфера", () => SelectSection("clipboard"), "clipboard"),
            new("Таймер и напоминания", () => SelectSection("timer"), "timer"),
            new("Скриншот, пипетка и запись экрана", () => SelectSection("screen"), "screen"),
            new("Текст текущей песни", () => SelectSection("lyrics"), "lyrics"),
            new("Погода", () => SelectSection("weather"), "weather"),
            new("Bluetooth, Wi-Fi, звук и уведомления", () => SelectSection("system"), "system"),
            new("Настройки острова", island.LaunchSettings)
        };
        string query = Query.Text.Trim();
        Results.ItemsSource = commands.Where(command => (command.Tool is null || appearance.IsToolVisible(command.Tool)) &&
            command.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        Results.SelectedIndex = Results.Items.Count > 0 ? 0 : -1;
    }

    private void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            RunSelected();
        else if (e.Key == Key.Down && Results.Items.Count > 0)
            Results.Focus();
    }

    private void OpenSearchResult(object sender, MouseButtonEventArgs e) => RunSelected();
    private void RunSelected()
    {
        if (Results.SelectedItem is Command command)
            command.Run();
    }

    private void ToggleClipboard(object sender, RoutedEventArgs e)
    {
        state.TrackClipboard = ClipboardEnabled.IsChecked == true;
        if (state.TrackClipboard)
            Status.Text = "Новые копирования появятся в списке.";
    }

    private void ClearHistory(object sender, RoutedEventArgs e) => state.ClipboardHistory.Clear();
    private void CopyHistory(object sender, RoutedEventArgs e)
    {
        if (History.SelectedItem is string text)
            CopyText(text);
    }

    private void CopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
            Status.Text = "Скопировано";
            island.NotifyTool("Скопировано");
        }
        catch (ExternalException) { Status.Text = "Буфер обмена занят."; }
    }

    private void NoteChanged(object sender, TextChangedEventArgs e)
    {
        saveNote.Stop();
        saveNote.Start();
    }

    private void SaveNote()
    {
        saveNote.Stop();
        if (Notes.Text != state.State.Note)
            state.Update(state.State with { Note = Notes.Text });
    }

    private bool ReadDuration(out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (ReadTimeField(Minutes.Text, 1440, out int minutes) && ReadTimeField(Seconds.Text, 86400, out int seconds)
            && minutes * 60 + seconds is > 0 and <= 86400)
        {
            duration = TimeSpan.FromSeconds(minutes * 60 + seconds);
            Status.Text = "";
            return true;
        }
        Status.Text = "Укажи время от 1 секунды до 24 часов.";
        return false;
    }

    private static bool ReadTimeField(string text, int max, out int value)
    {
        value = 0;
        return string.IsNullOrWhiteSpace(text) || (int.TryParse(text, out value) && value >= 0 && value <= max);
    }

    private void StartTimer(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.Now;
        state.Tick(now);
        if (state.TimerAt(now) is not null)
            state.ToggleTimerPause(now);
        else if (ReadDuration(out var duration))
            state.StartTimer(duration, now);
        RefreshTimer();
    }

    private void StartTimerPreset(object sender, RoutedEventArgs e)
    {
        string preset = (string)((Button)sender).Tag;
        Minutes.Text = preset;
        Seconds.Text = "00";
        state.StartTimer(TimeSpan.FromMinutes(int.Parse(preset, System.Globalization.CultureInfo.InvariantCulture)), DateTimeOffset.Now);
        Status.Text = "";
        RefreshTimer();
    }

    private void AddTimerMinute(object sender, RoutedEventArgs e)
    {
        state.AddTimerMinute(DateTimeOffset.Now);
        RefreshTimer();
    }

    private void CancelTimer(object sender, RoutedEventArgs e)
    {
        state.CancelTimer();
        RefreshTimer();
    }

    private void AddReminder(object sender, RoutedEventArgs e)
    {
        if (!ReadDuration(out var duration))
            return;
        string title = ReminderText.Text.Trim();
        if (title.Length == 0)
        {
            Status.Text = "Введи текст напоминания.";
            return;
        }
        state.Update(state.State with { Reminders = [.. state.State.Reminders, new(title, DateTimeOffset.Now + duration)] });
        ReminderText.Clear();
        Status.Text = "Напоминание сохранено.";
    }

    private void RemoveReminder(object sender, RoutedEventArgs e)
    {
        if (Reminders.SelectedItem is Command command)
            command.Run();
    }

    private void RecordScreen(object sender, RoutedEventArgs e) => Launch("SnippingTool.exe");
    private void OpenScreenshots(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ScreenshotFolder);
            Launch(ScreenshotFolder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status.Text = "Папка снимков недоступна.";
        }
    }

    private static string ScreenshotFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "FloatingIsland");
    private void OpenSystem(object sender, RoutedEventArgs e) => Launch((string)((Button)sender).Tag);

    private async void ListBluetooth(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var classic = DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)).AsTask(timeout.Token);
            var lowEnergy = DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)).AsTask(timeout.Token);
            var devices = (await Task.WhenAll(classic, lowEnergy)).SelectMany(found => found)
                .Select(device => device.Name).Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.CurrentCultureIgnoreCase).Order().ToList();
            BluetoothDevices.Text = devices.Count > 0 ? string.Join(Environment.NewLine, devices) : "Сопряжённых устройств нет.";
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
        {
            BluetoothDevices.Text = "Список Bluetooth недоступен.";
        }
        finally { button.IsEnabled = true; }
    }
    private void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Win32Exception) { Status.Text = "Не удалось открыть."; }
    }

    private void Screenshot(object sender, RoutedEventArgs e) => SelectScreen(false);
    private void PickColor(object sender, RoutedEventArgs e) => SelectScreen(true);

    private async void SelectScreen(bool pickColor)
    {
        selectingScreen = true;
        island.Hide();
        try
        {
            await Task.Delay(130);
            var selection = new ScreenSelection(island.MonitorBounds(), pickColor);
            if (selection.ShowDialog() != true)
                return;
            if (selection.HexColor is { } hex)
            {
                CopyText(hex);
                Status.Text = hex;
            }
            if (selection.Selection is { } snapshot)
            {
                string folder = ScreenshotFolder;
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, $"Снимок {DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}.png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(snapshot));
                using (var stream = File.Create(file))
                    encoder.Save(stream);
                try { Clipboard.SetImage(snapshot); }
                catch (ExternalException) { }
                Status.Text = $"Снимок сохранён · {snapshot.PixelWidth} × {snapshot.PixelHeight}";
                island.NotifyTool("Скриншот готов");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status.Text = error.Message;
        }
        finally
        {
            island.Show();
            selectingScreen = false;
            island.Activate();
        }
    }

    private async void LoadLyrics(object sender, RoutedEventArgs e)
    {
        if (island.CurrentLyricsTrack is not { } track)
        {
            Status.Text = "Включи трек в плеере Windows.";
            return;
        }
        var button = (Button)sender;
        button.IsEnabled = false;
        Status.Text = "Ищу текст…";
        try
        {
            var result = await island.SearchCurrentLyricsAsync(manual: true);
            if (island.CurrentLyricsTrack != track)
                Status.Text = "";
            else if (result is null)
                Status.Text = "Поиск занят. Попробуй через секунду.";
            else
                Status.Text = "";
        }
        finally { button.IsEnabled = true; }
    }

    private void OpenGenius(object sender, RoutedEventArgs e)
    {
        if (island.CurrentLyricsTrack is not { } track)
            return;
        string query = Uri.EscapeDataString((track.Artist + " " + track.Title).Trim());
        Launch("https://genius.com/search?q=" + query);
    }

    private async void LoadWeather(object sender, RoutedEventArgs e)
    {
        string city = City.Text.Trim();
        if (city.Length < 2)
        {
            Status.Text = "Укажи город.";
            return;
        }
        var button = (Button)sender;
        button.IsEnabled = false;
        Status.Text = "Загружаю погоду…";
        try
        {
            WeatherReport.Text = await ToolLookups.WeatherAsync(city);
            state.Update(state.State with { City = city });
            island.NotifyTool(WeatherReport.Text.Split(Environment.NewLine)[0]);
            Status.Text = "";
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException)
        {
            Status.Text = "Прогноз сейчас недоступен.";
        }
        finally { button.IsEnabled = true; }
    }

    private void RefreshLiveData()
    {
        RefreshTimer();
        bool hasTrack = island.CurrentLyricsTrack is not null;
        OpenGeniusButton.IsEnabled = hasTrack;
        var result = island.CurrentLyricsResult;
        bool timed = result is { Lines.Count: > 0 };
        var lines = timed ? result?.Lines : result?.Plain;
        if (!ReferenceEquals(LyricLines.ItemsSource, lines))
            LyricLines.ItemsSource = lines;
        bool searching = island.SearchingCurrentLyrics;
        bool geniusFallback = hasTrack && result is { HasLyrics: false } && !searching;
        OpenGeniusButton.Content = geniusFallback ? "Открыть резервный поиск на Genius" : "Искать на Genius";
        LyricSource.Text = timed ? result?.Source
            : lines is { Count: > 0 } ? $"{result?.Source} · без синхронизации"
            : searching ? "Ищу текст в доступных источниках…"
            : geniusFallback ? "Текст для острова не найден. Доступен поиск на Genius." : "";
        var line = island.ActiveLyric();
        CurrentLyric.Text = line?.Text ?? "";
        if (line is not null && !ReferenceEquals(LyricLines.SelectedItem, line))
        {
            LyricLines.SelectedItem = line;
            LyricLines.ScrollIntoView(line);
        }
    }

    private void RefreshTimer()
    {
        var timer = state.TimerAt(DateTimeOffset.Now);
        bool paused = timer?.Paused == true;
        Countdown.Text = timer?.Label ?? "00:00";
        CountdownStatus.Text = paused ? "На паузе" : timer is null ? "Готов" : "Осталось";
        CountdownRing.ShowProgress(timer?.Progress ?? 0, paused);
        TimerAction.Content = paused ? "Продолжить" : timer is null ? "Старт" : "Пауза";
        TimerAddMinute.IsEnabled = timer is { } active && active.Remaining < TimeSpan.FromDays(1);
        TimerReset.IsEnabled = timer is not null;
        TimerPresets.Visibility = timer is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleHotkey(object sender, RoutedEventArgs e)
    {
        bool wanted = Hotkey.IsChecked == true;
        if (!island.SetToolsHotkey(wanted))
        {
            Hotkey.IsChecked = false;
            Status.Text = "Alt+Пробел уже занят.";
        }
    }

    private void ToggleDownloads(object sender, RoutedEventArgs e)
    {
        if (!island.SetDownloadAlerts(DownloadAlerts.IsChecked == true))
        {
            DownloadAlerts.IsChecked = false;
            Status.Text = "Папка загрузок недоступна.";
        }
    }


}
