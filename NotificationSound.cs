using System.IO;
using System.Media;
using System.Text;

namespace Island;

internal sealed class NotificationSound : IDisposable
{
    private const int SampleRate = 24_000;
    private SoundPlayer? player;
    private int loadedVolume;
    private bool loadedTimer;

    public void Play(int volume, bool timer = false)
    {
        if (volume == 0)
            return;

        try
        {
            if (player is null || loadedVolume != volume || loadedTimer != timer)
            {
                Dispose();
                player = new SoundPlayer(CreateChime(volume, timer));
                loadedVolume = volume;
                loadedTimer = timer;
            }
            player.Play();
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            System.Diagnostics.Trace.TraceWarning("Unable to play the notification sound: {0}", error.Message);
        }
    }

    private static MemoryStream CreateChime(int volume, bool timer)
    {
        double duration = timer ? .59 : .38;
        int sampleCount = (int)(SampleRate * duration);
        int dataSize = sampleCount * sizeof(short);
        var stream = new MemoryStream(44 + dataSize);
        using var wave = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        wave.Write("RIFF"u8);
        wave.Write(36 + dataSize);
        wave.Write("WAVEfmt "u8);
        wave.Write(16);
        wave.Write((short)1); // PCM
        wave.Write((short)1); // Mono
        wave.Write(SampleRate);
        wave.Write(SampleRate * sizeof(short));
        wave.Write((short)sizeof(short));
        wave.Write((short)16);
        wave.Write("data"u8);
        wave.Write(dataSize);

        double gain = volume / 100d * (timer ? .52 : .38);
        for (int sample = 0; sample < sampleCount; sample++)
        {
            double time = (double)sample / SampleRate;
            double tail = Math.Clamp((duration - time) / .055, 0, 1);
            double signal = Tone(time, 659.25) + .7 * Tone(time - .074, 880);
            if (timer)
                signal += .8 * Tone(time - .19, 1046.5);
            wave.Write((short)(gain * tail * signal * short.MaxValue));
        }
        wave.Flush();
        stream.Position = 0;
        return stream;
    }

    private static double Tone(double time, double frequency)
    {
        if (time < 0)
            return 0;

        double phase = 2 * Math.PI * frequency * time;
        double envelope = Math.Min(1, time / .018) * Math.Exp(-time / .084);
        return envelope * (Math.Sin(phase) + .08 * Math.Sin(2 * phase));
    }

    public void Dispose()
    {
        if (player is null)
            return;
        player.Stop();
        player.Stream?.Dispose();
        player.Dispose();
        player = null;
    }
}
