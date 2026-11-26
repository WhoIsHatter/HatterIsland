using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Island;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct ScreenPoint(int X, int Y);

[StructLayout(LayoutKind.Sequential)]
internal struct ScreenRectangle
{
    public int Left, Top, Right, Bottom;

    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
    public readonly bool Contains(ScreenPoint point) =>
        point.X >= Left && point.X < Right && point.Y >= Top && point.Y < Bottom;

    public readonly ScreenPoint KeepInside(ScreenPoint position, ScreenRectangle window) => new(
        Math.Clamp(position.X, Left, Math.Max(Left, Right - window.Width)),
        Math.Clamp(position.Y, Top, Math.Max(Top, Bottom - window.Height)));
}

internal static class DesktopPlacement
{
    private const uint DefaultToPrimary = 1;
    private const uint DefaultToNearest = 2;
    private const uint KeepSizeZOrderAndActivation = 0x0001 | 0x0004 | 0x0010;
    private const int ExtendedStyle = -20;
    private const int ToolWindow = 0x00000080;
    private const int AppWindow = 0x00040000;
    private const int Transparent = 0x00000020;
    private const int NoActivate = 0x08000000;
    private const uint FrameChanged = 0x0020;
    private const uint HotkeyNoRepeat = 0x4000;
    internal const int PanelHotkeyId = 1;
    internal const int PuppetPlacementResetHotkeyId = 2;
    private static (IntPtr Window, uint Owner, bool Optimize)? lastFullscreenApp;
    private static (IntPtr Window, uint Owner, bool Minecraft)? lastMinecraftApp;

    public static IntPtr? MinecraftForeground()
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return null;
        GetWindowThreadProcessId(foreground, out uint owner);
        if (owner == Environment.ProcessId)
            return null;
        if (lastMinecraftApp is { } cached && cached.Window == foreground && cached.Owner == owner)
            return cached.Minecraft ? foreground : IntPtr.Zero;

        bool minecraft = false;
        try
        {
            using var process = Process.GetProcessById((int)owner);
            var title = new StringBuilder(256);
            GetWindowText(foreground, title, title.Capacity);
            minecraft = IsMinecraftWindow(process.ProcessName, title.ToString());
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return IntPtr.Zero;
        }
        lastMinecraftApp = (foreground, owner, minecraft);
        return minecraft ? foreground : IntPtr.Zero;
    }

    internal static bool IsMinecraftWindow(string process, string title)
    {
        if (process.Equals("Minecraft.Windows", StringComparison.OrdinalIgnoreCase))
            return true;
        if (title.Contains("Launcher", StringComparison.OrdinalIgnoreCase))
            return false;
        if (process.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
            return title.Equals("Minecraft", StringComparison.OrdinalIgnoreCase);
        return (process.Equals("javaw", StringComparison.OrdinalIgnoreCase) ||
                process.Equals("java", StringComparison.OrdinalIgnoreCase)) &&
            title.Contains("Minecraft", StringComparison.OrdinalIgnoreCase);
    }

    public static void KeepAbove(IntPtr window, IntPtr foreground)
    {
        if (window == IntPtr.Zero || foreground == IntPtr.Zero)
            return;
        const uint PreviousInZOrder = 3;
        IntPtr above = GetWindow(window, PreviousInZOrder);
        for (int index = 0; index < 256 && above != IntPtr.Zero; index++, above = GetWindow(above, PreviousInZOrder))
        {
            if (above != foreground)
                continue;
            const uint NoResizeMoveOrActivate = 0x0001 | 0x0002 | 0x0010;
            SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, NoResizeMoveOrActivate);
            return;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);

    public static bool TryGetBounds(IntPtr window, out ScreenRectangle bounds) => GetWindowRect(window, out bounds);

    public static ScreenRectangle GetWorkArea(ScreenPoint? point) =>
        ReadWorkArea(MonitorFromPoint(point ?? default, DefaultToPrimary));

    public static ScreenRectangle GetWorkArea(ScreenRectangle bounds) =>
        ReadWorkArea(MonitorFromRect(ref bounds, DefaultToNearest));

    public static ScreenRectangle GetNearestWorkArea(ScreenPoint point) =>
        ReadWorkArea(MonitorFromPoint(point, DefaultToNearest));

    public static double GetMonitorScale(ScreenPoint point, double fallback) =>
        GetScaleFactorForMonitor(MonitorFromPoint(point, DefaultToNearest), out int scale) == 0 && scale > 0
            ? scale / 100d
            : fallback;

    [DllImport("shcore.dll")]
    private static extern int GetScaleFactorForMonitor(IntPtr monitor, out int scale);

    public static ScreenRectangle GetMonitorBounds(ScreenPoint point)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromPoint(point, DefaultToNearest), ref info);
        return info.Monitor;
    }

    public static bool? ShouldOptimizeFullscreenForeground(ScreenPoint anchor)
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return null;
        GetWindowThreadProcessId(foreground, out uint owner);
        if (owner == Environment.ProcessId)
            return null;
        ScreenPoint origin = default;
        if (foreground == GetShellWindow() || !GetClientRect(foreground, out var client) ||
            !ClientToScreen(foreground, ref origin))
            return false;

        var monitor = GetMonitorBounds(anchor);
        const int tolerance = 2;
        bool coversMonitor = monitor.Width > 0 && monitor.Height > 0 &&
            Math.Abs(origin.X - monitor.Left) <= tolerance && Math.Abs(origin.Y - monitor.Top) <= tolerance &&
            Math.Abs(client.Width - monitor.Width) <= tolerance && Math.Abs(client.Height - monitor.Height) <= tolerance;
        if (!coversMonitor)
        {
            lastFullscreenApp = null;
            return false;
        }

        if (lastFullscreenApp is { } cached && cached.Window == foreground && cached.Owner == owner)
            return cached.Optimize;
        bool optimize = ShouldOptimizeFullscreenOwner(owner);
        lastFullscreenApp = (foreground, owner, optimize);
        return optimize;
    }

    // Discord screen shares can cover the monitor without being a fullscreen game.
    private static bool ShouldOptimizeFullscreenOwner(uint owner)
    {
        try
        {
            using var process = Process.GetProcessById((int)owner);
            return process.ProcessName.ToUpperInvariant() is not
                ("DISCORD" or "DISCORDPTB" or "DISCORDCANARY" or "DISCORDDEVELOPMENT" or "VESKTOP");
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return true;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out ScreenRectangle rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref ScreenPoint point);

    public static bool SetPanelHotkey(IntPtr window, bool enabled)
    {
        UnregisterHotKey(window, PanelHotkeyId);
        const uint alt = 0x0001;
        const uint space = 0x20;
        return !enabled || RegisterHotKey(window, PanelHotkeyId, HotkeyNoRepeat | alt, space);
    }

    public static void SetPuppetPlacementResetHotkey(IntPtr window, bool enabled)
    {
        UnregisterHotKey(window, PuppetPlacementResetHotkeyId);
        const uint altControlShift = 0x0001 | 0x0002 | 0x0004;
        const uint digitFive = 0x35;
        if (enabled)
            RegisterHotKey(window, PuppetPlacementResetHotkeyId, HotkeyNoRepeat | altControlShift, digitFive);
    }

    public static string? FindKnownDownloads()
    {
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        int result = SHGetKnownFolderPath(in downloads, 0, IntPtr.Zero, out var path);
        try { return result >= 0 ? Marshal.PtrToStringUni(path) : null; }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    public static void Move(IntPtr window, ScreenPoint point) =>
        SetWindowPos(window, IntPtr.Zero, point.X, point.Y, 0, 0, KeepSizeZOrderAndActivation);

    public static void PlaceOverlay(IntPtr overlay, IntPtr island, ScreenRectangle area) =>
        SetWindowPos(overlay, island, area.Left, area.Top, area.Width, area.Height, 0x0010);

    public static void ConfigureToolWindow(IntPtr window, bool clickThrough = false, bool activate = false)
    {
        int current = GetWindowLong(window, ExtendedStyle);
        int style = (current & ~(AppWindow | NoActivate | Transparent)) | ToolWindow;
        if (!activate)
            style |= NoActivate;
        if (clickThrough)
            style |= Transparent;
        if (current == style)
            return;
        SetWindowLong(window, ExtendedStyle, style);
        SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, KeepSizeZOrderAndActivation | 0x0002 | FrameChanged);
    }

    public static void ConfigureOwner(IntPtr window)
    {
        IntPtr owner = GetWindow(window, 4);
        if (owner != IntPtr.Zero && !IsWindowVisible(owner))
            ConfigureToolWindow(owner);
    }

    public static (int Percent, bool Charging)? ReadBattery()
    {
        if (!GetSystemPowerStatus(out var status) || status.BatteryPercent > 100 || (status.BatteryFlag & 128) != 0)
            return null;
        return (status.BatteryPercent, (status.BatteryFlag & 8) != 0);
    }

    public static bool IsDragButtonDown() =>
        GetAsyncKeyState(GetSystemMetrics(23) == 0 ? 1 : 2) < 0;

    public static bool IsShiftDown() => GetAsyncKeyState(0x10) < 0;

    public static bool TryGetPointer(out ScreenPoint point) => GetCursorPos(out point);

    public static bool IsWindowAt(IntPtr window, ScreenPoint point)
    {
        if (window == IntPtr.Zero)
            return false;
        IntPtr hit = WindowFromPoint(point);
        // A visible part of an owned click-through lyric layer can be returned during a window update.
        while (hit != IntPtr.Zero && hit != window && (GetWindowLong(hit, ExtendedStyle) & Transparent) != 0)
            hit = GetWindow(hit, 4); // GW_OWNER
        return hit == window;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(ScreenPoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus, BatteryFlag, BatteryPercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out ScreenPoint point);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    [DllImport("user32.dll")]
    internal static extern bool AddClipboardFormatListener(IntPtr window);

    [DllImport("user32.dll")]
    internal static extern bool RemoveClipboardFormatListener(IntPtr window);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token, out IntPtr path);

    private static ScreenRectangle ReadWorkArea(IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(monitor, ref info);
        return info.Work;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public ScreenRectangle Monitor;
        public ScreenRectangle Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out ScreenRectangle bounds);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(ScreenPoint point, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref ScreenRectangle bounds, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
