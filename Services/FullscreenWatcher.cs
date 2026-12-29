using System;
using System.Text;
using System.Runtime.InteropServices;

namespace ClassIsland.TidyMode.Services;

/// <summary>
/// 判断"现在前台是不是有个全屏窗口"——全屏视频、全屏网页播放器、全屏课件都算。
/// 不猜进程名，只看窗口是否整块盖住了它所在的显示器。
/// </summary>
internal static class FullscreenWatcher
{
    private const uint MonitorDefaultToNearest = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder buffer, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder buffer, int size);

    // 桌面、任务栏这类"铺满屏幕"的窗口不算视频
    private static readonly string[] IgnoredClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    public static bool IsForegroundFullscreen(out string title)
    {
        title = "";
        try
        {
            var hWnd = GetForegroundWindow();
            if (hWnd == IntPtr.Zero)
            {
                return false;
            }

            GetWindowThreadProcessId(hWnd, out var processId);
            if (processId == (uint)Environment.ProcessId)
            {
                // 我们自己（ClassIsland 的主界面）不算
                return false;
            }

            var className = ReadText(hWnd, GetClassName);
            if (Array.Exists(IgnoredClasses, x => string.Equals(x, className, StringComparison.Ordinal)))
            {
                return false;
            }

            var monitor = MonitorFromWindow(hWnd, MonitorDefaultToNearest);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            {
                return false;
            }

            if (!GetWindowRect(hWnd, out var rect))
            {
                return false;
            }

            const int tolerance = 2;
            var coversMonitor = rect.Left <= info.Monitor.Left + tolerance
                                && rect.Top <= info.Monitor.Top + tolerance
                                && rect.Right >= info.Monitor.Right - tolerance
                                && rect.Bottom >= info.Monitor.Bottom - tolerance;

            title = ReadText(hWnd, GetWindowText);
            return coversMonitor;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadText(IntPtr hWnd, Func<IntPtr, StringBuilder, int, int> read)
    {
        var buffer = new StringBuilder(512);
        read(hWnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }
}
