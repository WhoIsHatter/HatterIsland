using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;

namespace Island;

internal sealed class MotionFrameClock
{
    private readonly DispatcherTimer fallback = new(DispatcherPriority.Input)
    {
        Interval = TimeSpan.FromMilliseconds(12)
    };
    private readonly long origin = Stopwatch.GetTimestamp();
    private TimeSpan lastFrame;
    private TimeSpan? lastRender;
    private Action<TimeSpan>? updates;

    public MotionFrameClock() => fallback.Tick += OnFallbackTick;

    public void Subscribe(Action<TimeSpan> update)
    {
        if (updates is null)
        {
            lastFrame = Stopwatch.GetElapsedTime(origin);
            lastRender = null;
            CompositionTarget.Rendering += OnRendering;
            fallback.Start();
        }
        updates += update;
    }

    public void Unsubscribe(Action<TimeSpan> update)
    {
        updates -= update;
        if (updates is not null)
            return;
        fallback.Stop();
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var timestamp = ((RenderingEventArgs)e).RenderingTime;
        if (lastRender == timestamp)
            return;
        lastRender = timestamp;
        Tick(TimeSpan.FromMilliseconds(2));
    }

    // Native window positions can still be updated when WPF skips a render callback.
    private void OnFallbackTick(object? sender, EventArgs e) => Tick(TimeSpan.FromMilliseconds(21));

    private void Tick(TimeSpan minimumInterval)
    {
        TimeSpan now = Stopwatch.GetElapsedTime(origin);
        if (now - lastFrame < minimumInterval)
            return;
        lastFrame = now;
        updates?.Invoke(now);
    }
}
