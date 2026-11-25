using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Island;

internal static class WindowsAudioMixer
{
    internal readonly record struct AppVolume(string Key, string Name, int Percent);

    public static AppVolume[] Read(IReadOnlyDictionary<string, int> changes)
    {
        var apps = new Dictionary<string, AppVolume>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                    ReadDevice(device, apps, changes);
            }
        }
        catch (Exception error) when (AudioUnavailable(error))
        {
            Trace.TraceWarning(error.Message);
        }
        return apps.Values.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static void ReadDevice(MMDevice device, Dictionary<string, AppVolume> apps,
        IReadOnlyDictionary<string, int> changes)
    {
        try
        {
            if (device.AudioSessionManager.Sessions is not { } sessions)
                return;
            for (int i = 0; i < sessions.Count; i++)
            {
                using var session = sessions[i];
                ReadSession(session, apps, changes);
            }
        }
        catch (Exception error) when (AudioUnavailable(error))
        {
            Trace.TraceWarning(error.Message);
        }
    }

    private static void ReadSession(AudioSessionControl session, Dictionary<string, AppVolume> apps,
        IReadOnlyDictionary<string, int> changes)
    {
        try
        {
            if (session.State == AudioSessionState.AudioSessionStateExpired || session.IsSystemSoundsSession ||
                session.SimpleAudioVolume is not { } volume)
                return;
            uint pid = session.GetProcessID;
            if (pid == 0 || pid == Environment.ProcessId)
                return;
            using var process = Process.GetProcessById((int)pid);
            string key = process.ProcessName;
            if (changes.TryGetValue(key, out int value))
            {
                volume.Volume = Math.Clamp(value, 0, 100) / 100f;
                if (value > 0 && volume.Mute)
                    volume.Mute = false;
            }
            int percent = volume.Mute ? 0 : (int)Math.Round(volume.Volume * 100);
            if (!apps.TryGetValue(key, out var existing) || existing.Percent < percent)
                apps[key] = new AppVolume(key, AppName(key), percent);
        }
        catch (Exception error) when (AudioUnavailable(error))
        {
            // A session can disappear between enumeration and reading or writing its volume.
        }
    }

    private static string AppName(string name) => name.ToLowerInvariant() switch
    {
        "cs2" => "Counter-Strike 2",
        "chrome" => "Google Chrome",
        "msedge" => "Microsoft Edge",
        "firefox" => "Firefox",
        "spotify" => "Spotify",
        "discord" => "Discord",
        "discordptb" => "Discord PTB",
        "discordcanary" => "Discord Canary",
        "telegram" => "Telegram",
        _ => name
    };

    private static bool AudioUnavailable(Exception error) => error is COMException or Win32Exception
        or ArgumentException or InvalidOperationException or UnauthorizedAccessException;
}
