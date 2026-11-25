using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace Island;

internal sealed class MusicBassMeter : IDisposable
{
    private BassStream? stream;
    private long lastAttempt;

    public float Level => Volatile.Read(ref stream)?.Level ?? 0;
    public float Power => Volatile.Read(ref stream)?.Power ?? 0;

    public void SetActive(bool active)
    {
        if (!active)
        {
            Interlocked.Exchange(ref stream, null)?.Capture.StopRecording();
            lastAttempt = 0;
            return;
        }
        if (lastAttempt != 0 && Stopwatch.GetElapsedTime(lastAttempt).TotalSeconds < 3)
            return;

        lastAttempt = Stopwatch.GetTimestamp();
        WasapiLoopbackCapture? capture = null;
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var endpoint = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            string deviceId = endpoint.ID;
            if (Volatile.Read(ref stream)?.DeviceId == deviceId)
                return;
            Interlocked.Exchange(ref stream, null)?.Capture.StopRecording();
            capture = new WasapiLoopbackCapture(endpoint);
            var format = capture.WaveFormat;
            if (format.Encoding != WaveFormatEncoding.IeeeFloat || format.BitsPerSample != 32)
            {
                format = WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.Channels);
                capture.WaveFormat = format;
            }
            var next = new BassStream(capture, format) { DeviceId = deviceId };
            capture.DataAvailable += next.Read;
            capture.RecordingStopped += (_, _) =>
            {
                Interlocked.CompareExchange(ref stream, null, next);
                next.Capture.Dispose();
            };
            Volatile.Write(ref stream, next);
            capture.StartRecording();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or NotSupportedException)
        {
            if (capture is not null)
            {
                Volatile.Write(ref stream, null);
                capture.Dispose();
            }
            Trace.TraceWarning(error.Message);
        }
    }

    public void Dispose() => SetActive(false);

    private sealed class BassStream(WasapiLoopbackCapture capture, WaveFormat format)
    {
        private readonly BiQuadFilter upper = BiQuadFilter.LowPassFilter(format.SampleRate, 145, .707f);
        private readonly BiQuadFilter lower = BiQuadFilter.HighPassFilter(format.SampleRate, 28, .707f);
        private float level;
        private float power;
        private long lastSamples;
        public WasapiLoopbackCapture Capture { get; } = capture;
        public string? DeviceId { get; init; }

        private bool Fresh => Stopwatch.GetElapsedTime(Volatile.Read(ref lastSamples)).TotalMilliseconds < 185;
        public float Level => Fresh ? Volatile.Read(ref level) : 0;
        public float Power => Fresh ? Volatile.Read(ref power) : 0;

        public void Read(object? sender, WaveInEventArgs args)
        {
            var samples = MemoryMarshal.Cast<byte, float>(args.Buffer.AsSpan(0, args.BytesRecorded));
            int frames = samples.Length / format.Channels;
            if (frames == 0)
                return;
            double energy = 0;
            double broadband = 0;
            int end = frames * format.Channels;
            for (int i = 0; i < end; i += format.Channels)
            {
                float sample = format.Channels == 1 ? samples[i] : (samples[i] + samples[i + 1]) * .5f;
                sample = float.IsFinite(sample) ? sample : 0;
                float bass = lower.Transform(upper.Transform(sample));
                energy += bass * bass;
                broadband += sample * sample;
            }
            Volatile.Write(ref level, (float)Math.Clamp(Math.Sqrt(energy / frames) * 5, 0, 1));
            Volatile.Write(ref power, (float)Math.Clamp(Math.Sqrt(broadband / frames) * 4, 0, 1));
            Volatile.Write(ref lastSamples, Stopwatch.GetTimestamp());
        }
    }
}
