using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Island;

internal sealed class WindowsBannerSuppression
{
    internal const string RestoreArgument = "--restore-windows-banners";
    private const string Normal = "Microsoft.QuietHoursProfile.Unrestricted";
    private const string Priority = "Microsoft.QuietHoursProfile.PriorityOnly";
    private static readonly Guid QuietHoursClass = new("F53321FA-34F8-4B7F-B9A3-361877CB94CF");
    private EventWaitHandle? restored;

    [ComImport, Guid("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IQuietHoursSettings
    {
        void GetUserSelectedProfile(out IntPtr profile);
        void SetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string profile);
    }

    public void Apply(bool suppress)
    {
        try
        {
            if (suppress && restored is null)
                Suppress();
            else if (!suppress && restored is not null)
            {
                Restore();
                restored.Set();
                restored.Dispose();
                restored = null;
            }
        }
        catch (Exception error) when (error is COMException or InvalidCastException or Win32Exception)
        {
            Trace.TraceWarning($"Unable to change Windows banner visibility: {error.Message}");
        }
    }

    private void Suppress()
    {
        if (Environment.ProcessPath is not { } executable ||
            WithQuietHours(ReadProfile) != Normal)
            return;

        // Start a cleanup process before changing the shell setting, so a force-close can restore it.
        string name = "Local\\FloatingIsland." + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".ready");
        var finished = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        try
        {
            using var parent = Process.GetCurrentProcess();
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(RestoreArgument);
            start.ArgumentList.Add(parent.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(name);
            using var worker = Process.Start(start);
            if (worker is null || !ready.WaitOne(TimeSpan.FromMilliseconds(1500)))
                return;
            if (WithQuietHours(settings =>
                {
                    if (ReadProfile(settings) != Normal)
                        return false;
                    settings.SetUserSelectedProfile(Priority);
                    return true;
                }))
                restored = finished;
        }
        finally
        {
            if (restored != finished)
            {
                finished.Set();
                finished.Dispose();
            }
        }
    }

    internal static void WaitAndRestore(int processId, string name)
    {
        try
        {
            using var finished = EventWaitHandle.OpenExisting(name);
            using var ready = EventWaitHandle.OpenExisting(name + ".ready");
            using var parent = Process.GetProcessById(processId);
            using var processExit = new ProcessExitHandle(parent);
            ready.Set();
            if (WaitHandle.WaitAny([finished, processExit]) == 1)
                Restore();
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or COMException or
            WaitHandleCannotBeOpenedException or InvalidCastException or Win32Exception)
        {
            Trace.TraceWarning($"Unable to restore Windows banners: {error.Message}");
        }
    }

    private static void Restore() => WithQuietHours(settings =>
    {
        if (ReadProfile(settings) == Priority)
            settings.SetUserSelectedProfile(Normal);
        return true;
    });

    private static string? ReadProfile(IQuietHoursSettings settings)
    {
        settings.GetUserSelectedProfile(out IntPtr profile);
        try { return Marshal.PtrToStringUni(profile); }
        finally { Marshal.FreeCoTaskMem(profile); }
    }

    private static T WithQuietHours<T>(Func<IQuietHoursSettings, T> operation)
    {
        var instance = Activator.CreateInstance(Type.GetTypeFromCLSID(QuietHoursClass, throwOnError: true)!)!;
        try { return operation((IQuietHoursSettings)instance); }
        finally { Marshal.ReleaseComObject(instance); }
    }

    private sealed class ProcessExitHandle : WaitHandle
    {
        public ProcessExitHandle(Process process) =>
            SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(process.Handle, ownsHandle: false);
    }
}
