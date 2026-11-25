using System.Runtime.InteropServices;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Island;

internal sealed record IslandNotification(string App, string Title, string Body);

internal sealed class WindowsNotificationFeed : IDisposable
{
    private readonly DispatcherTimer timer;
    private readonly Action<IslandNotification> onNotification;
    private readonly Action onAccessLost;
    private readonly HashSet<(uint Id, DateTimeOffset Created)> seen = [];
    private UserNotificationListener? listener;
    private int generation;
    private bool reading;
    private bool disposed;

    public WindowsNotificationFeed(Dispatcher dispatcher, Action<IslandNotification> onNotification, Action onAccessLost)
    {
        this.onNotification = onNotification;
        this.onAccessLost = onAccessLost;
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += async (_, _) => await ReadNewAsync();
    }

    public bool Enabled => listener is not null;

    public async Task<UserNotificationListenerAccessStatus> StartAsync(bool ask)
    {
        if (disposed)
            return UserNotificationListenerAccessStatus.Denied;
        if (Enabled)
            return UserNotificationListenerAccessStatus.Allowed;

        var currentGeneration = ++generation;
        var source = UserNotificationListener.Current;
        var access = source.GetAccessStatus();
        if (ask && access == UserNotificationListenerAccessStatus.Unspecified)
            access = await source.RequestAccessAsync();
        if (access != UserNotificationListenerAccessStatus.Allowed)
            return access;

        var existing = await source.GetNotificationsAsync(NotificationKinds.Toast);
        if (currentGeneration != generation)
            return UserNotificationListenerAccessStatus.Denied;
        seen.UnionWith(existing.Select(item => (item.Id, item.CreationTime)));
        listener = source;
        // Unpackaged desktop apps can query the feed but may not subscribe to NotificationChanged.
        timer.Start();
        return access;
    }

    private async Task ReadNewAsync()
    {
        if (reading || listener is not { } source)
            return;

        var currentGeneration = generation;
        reading = true;
        try
        {
            if (source.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
            {
                Stop();
                onAccessLost();
                return;
            }

            var items = await source.GetNotificationsAsync(NotificationKinds.Toast);
            if (currentGeneration != generation)
                return;
            if (seen.Count > 1024)
                seen.IntersectWith(items.Select(item => (item.Id, item.CreationTime)));
            foreach (var item in items.OrderBy(item => item.CreationTime))
            {
                if (seen.Add((item.Id, item.CreationTime)) && Read(item) is { } notification)
                    onNotification(notification);
            }
        }
        catch (UnauthorizedAccessException) when (currentGeneration == generation)
        {
            Stop();
            onAccessLost();
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(error.Message);
        }
        finally { reading = false; }
    }

    private static IslandNotification? Read(UserNotification item)
    {
        try
        {
            var visual = item.Notification.Visual;
            var generic = visual.GetBinding(KnownNotificationBindings.ToastGeneric);
            var elements = (generic ?? visual.Bindings.FirstOrDefault())?.GetTextElements() ?? [];
            string[] lines = elements.Select(text => text.Text?.Trim() ?? "")
                .Where(text => text.Length > 0).ToArray();
            return new(ReadAppName(item), lines.FirstOrDefault() ?? "Новое уведомление", string.Join(" · ", lines.Skip(1)));
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string ReadAppName(UserNotification item)
    {
        try
        {
            string? name = item.AppInfo?.DisplayInfo?.DisplayName;
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or ArgumentException)
        {
            System.Diagnostics.Trace.TraceWarning("Windows could not resolve the notification sender.");
        }
        return "Уведомление Windows";
    }

    public void Stop()
    {
        generation++;
        timer.Stop();
        listener = null;
        seen.Clear();
    }

    public void Dispose()
    {
        disposed = true;
        Stop();
    }
}
