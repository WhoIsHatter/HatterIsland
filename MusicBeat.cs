using System.Diagnostics;
using System.Windows.Threading;

namespace Island;

internal sealed class MusicBeat : IDisposable
{
    private readonly MusicBassMeter meter = new();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(32)
    };
    private readonly MusicDynamics dynamics = new();
    private long lastTick;
    private MusicPulse previous;

    public MusicBeat() => timer.Tick += (_, _) =>
    {
        meter.SetActive(true);
        long now = Stopwatch.GetTimestamp();
        double elapsed = Math.Clamp(Stopwatch.GetElapsedTime(lastTick, now).TotalSeconds, 0, .10);
        lastTick = now;
        Publish(dynamics.Update(meter.Level, meter.Power, elapsed));
    };

    public event Action<MusicPulse>? Changed;

    public void SetActive(bool active)
    {
        if (timer.IsEnabled == active)
            return;
        if (active)
        {
            meter.SetActive(true);
            lastTick = Stopwatch.GetTimestamp();
            timer.Start();
        }
        else
        {
            timer.Stop();
            meter.SetActive(false);
            dynamics.Reset();
            Publish(default);
        }
    }

    private void Publish(MusicPulse value)
    {
        if (previous == value)
            return;
        previous = value;
        Changed?.Invoke(value);
    }

    public void Dispose()
    {
        timer.Stop();
        meter.Dispose();
    }
}

internal readonly record struct MusicPulse(double Bass, double Quiet, double Impact, double Accent);

internal sealed class MusicDynamics
{
    private double bass;
    private double quiet;
    private double impact;
    private double quietTime;
    private double previousBeatLevel;
    private double averageBeatLevel;
    private double accentCooldown;
    private bool armed;

    public MusicPulse Update(double low, double broad, double seconds)
    {
        double level = Math.Clamp((low - .018) * 1.2, 0, 1);
        bass = Approach(bass, level, seconds, level > bass ? .035 : .15);
        double energy = Math.Max(low, broad);
        quietTime = energy < .11 ? quietTime + seconds : 0;
        armed |= quietTime >= .44;
        quiet = Approach(quiet, 1 - IslandMotion.SmoothStep((energy - .065) / .18), seconds,
            energy < .18 ? .40 : .13);
        if (armed && (low >= .29 || broad >= .37))
        {
            armed = false;
            impact = 1;
        }
        else
        {
            impact = Approach(impact, 0, seconds, .16);
        }
        double beatLevel = .72 * low + .28 * broad;
        double rise = beatLevel - previousBeatLevel;
        previousBeatLevel = beatLevel;
        accentCooldown = Math.Max(0, accentCooldown - seconds);
        double accent = 0;
        if (accentCooldown == 0 && beatLevel >= .28 && rise >= .105 && beatLevel >= averageBeatLevel + .12)
        {
            accent = Math.Clamp(.5 + rise, .5, 1);
            accentCooldown = .52;
        }
        averageBeatLevel = Approach(averageBeatLevel, beatLevel, seconds, .46);
        return new MusicPulse(bass, quiet, impact, accent);
    }

    private static double Approach(double value, double target, double seconds, double timeConstant)
    {
        double next = target + (value - target) * Math.Exp(-seconds / timeConstant);
        return Math.Abs(next - target) < .004 ? target : next;
    }

    public void Reset()
    {
        bass = quiet = impact = quietTime = 0;
        previousBeatLevel = averageBeatLevel = accentCooldown = 0;
        armed = false;
    }
}
