using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace CellPilot.Helpers;

/// <summary>
/// Windows 11 Taskbar overlay helper using Win32 Window Ownership (GWLP_HWNDPARENT = Shell_TrayWnd)
/// on a top-level layered WPF window.
/// - Preserves 100% crisp WPF AllowsTransparency rendering (unlike cross-process WS_CHILD SetParent).
/// - Guarantees the pill stays strictly above Shell_TrayWnd in Z-order whenever Start Menu or Taskbar
///   is clicked (Win32 always keeps owned windows above their owner!).
/// - Accurately hides only during true fullscreen games, videos, or presentations.
/// </summary>
public static class TaskbarNativeHelper
{
    private const int GwlExStyle = -20;
    private const int GwlpHwndParent = -8;

    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private static readonly IntPtr HwndTopMost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint MonitorDefaultToNearest = 2;
    private const uint GwHwndPrev = 3;
    private const uint GwOwner = 4;

    private const int QunsRunningD3dFullScreen = 3;
    private const int QunsPresentationMode = 4;

    private static readonly HashSet<string> ShellWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow",
        "TaskListThumbnailWnd",
        "MultitaskingViewFrame"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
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
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        => IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
            : SetWindowLong32(hWnd, nIndex, dwNewLong);

    /// <summary>
    /// Configures the top-level layered pill as a non-activating tool window OWNED by Shell_TrayWnd.
    /// Win32 guarantees an owned window always stays strictly above its owner (Shell_TrayWnd)
    /// even when clicking Start Menu or the Taskbar!
    /// </summary>
    public static void ConfigureOwnedTaskbarOverlay(Window pillWindow)
    {
        IntPtr pillHwnd = new WindowInteropHelper(pillWindow).Handle;
        if (pillHwnd == IntPtr.Zero) return;

        int exStyle = GetWindowLong(pillHwnd, GwlExStyle);
        _ = SetWindowLong(pillHwnd, GwlExStyle, exStyle | WsExToolWindow | WsExNoActivate);

        IntPtr trayHwnd = FindWindow("Shell_TrayWnd", null);
        if (trayHwnd != IntPtr.Zero && IsWindow(trayHwnd))
        {
            if (GetWindow(pillHwnd, GwOwner) != trayHwnd)
                _ = SetWindowLongPtrCompat(pillHwnd, GwlpHwndParent, trayHwnd);
        }
    }

    /// <summary>
    /// Ensures Shell_TrayWnd ownership is intact (handles explorer.exe restarts) and keeps the
    /// pill cleanly above the taskbar without stealing focus.
    /// </summary>
    public static void EnsureOwnedAboveTaskbar(Window pillWindow, bool force = false)
    {
        IntPtr pillHwnd = new WindowInteropHelper(pillWindow).Handle;
        if (pillHwnd == IntPtr.Zero) return;

        IntPtr trayHwnd = FindWindow("Shell_TrayWnd", null);
        if (trayHwnd == IntPtr.Zero || !IsWindow(trayHwnd)) return;

        bool reboundOwner = false;
        if (GetWindow(pillHwnd, GwOwner) != trayHwnd)
        {
            _ = SetWindowLongPtrCompat(pillHwnd, GwlpHwndParent, trayHwnd);
            reboundOwner = true;
        }

        if (force || reboundOwner || IsWindowAbove(trayHwnd, pillHwnd))
        {
            _ = SetWindowPos(pillHwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WmNull = 0x0000;

    public static void PrepareForContextMenu(Window pillWindow)
    {
        IntPtr pillHwnd = new WindowInteropHelper(pillWindow).Handle;
        if (pillHwnd == IntPtr.Zero) return;

        // Temporarily clear WS_EX_NOACTIVATE and give foreground activation so WPF's ContextMenu
        // receives standard focus-loss / click-outside dismissal from Windows immediately.
        int exStyle = GetWindowLong(pillHwnd, GwlExStyle);
        _ = SetWindowLong(pillHwnd, GwlExStyle, exStyle & ~WsExNoActivate);
        _ = SetForegroundWindow(pillHwnd);
    }

    public static void RestoreAfterContextMenu(Window pillWindow)
    {
        IntPtr pillHwnd = new WindowInteropHelper(pillWindow).Handle;
        if (pillHwnd == IntPtr.Zero) return;

        int exStyle = GetWindowLong(pillHwnd, GwlExStyle);
        _ = SetWindowLong(pillHwnd, GwlExStyle, exStyle | WsExToolWindow | WsExNoActivate);
        _ = PostMessage(pillHwnd, WmNull, IntPtr.Zero, IntPtr.Zero);
    }

    public static void DetachOwner(Window pillWindow)
    {
        IntPtr pillHwnd = new WindowInteropHelper(pillWindow).Handle;
        if (pillHwnd == IntPtr.Zero) return;
        try
        {
            if (GetWindow(pillHwnd, GwOwner) != IntPtr.Zero)
                _ = SetWindowLongPtrCompat(pillHwnd, GwlpHwndParent, IntPtr.Zero);
        }
        catch { }
    }

    private static bool IsWindowAbove(IntPtr candidateAbove, IntPtr referenceHwnd)
    {
        IntPtr cur = GetWindow(referenceHwnd, GwHwndPrev);
        int guard = 0;
        while (cur != IntPtr.Zero && guard++ < 600)
        {
            if (cur == candidateAbove)
                return true;
            cur = GetWindow(cur, GwHwndPrev);
        }
        return false;
    }

    /// <summary>
    /// Returns true ONLY when a genuine fullscreen game, borderless video player, or presentation covers
    /// the primary taskbar monitor. Never false-triggers on Windows 11 Start Menu, Search, or Desktop.
    /// </summary>
    public static bool IsFullscreenAppActive(Window? pillWindow = null)
    {
        try
        {
            if (SHQueryUserNotificationState(out int state) == 0)
            {
                if (state == QunsRunningD3dFullScreen || state == QunsPresentationMode)
                    return true;
            }

            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero)
                return false;

            IntPtr trayHwnd = FindWindow("Shell_TrayWnd", null);
            IntPtr pillHwnd = pillWindow is not null ? new WindowInteropHelper(pillWindow).Handle : IntPtr.Zero;
            if (fg == trayHwnd || fg == pillHwnd)
                return false;

            var cls = new StringBuilder(128);
            if (GetClassName(fg, cls, cls.Capacity) > 0 && ShellWindowClasses.Contains(cls.ToString()))
                return false;

            if (!GetWindowRect(fg, out NativeRect fgRect))
                return false;

            IntPtr fgMon = MonitorFromWindow(fg, MonitorDefaultToNearest);
            IntPtr trayMon = trayHwnd != IntPtr.Zero ? MonitorFromWindow(trayHwnd, MonitorDefaultToNearest) : fgMon;
            if (fgMon == IntPtr.Zero || fgMon != trayMon)
                return false;

            var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(fgMon, ref mi))
                return false;

            return fgRect.Left <= mi.Monitor.Left
                && fgRect.Top <= mi.Monitor.Top
                && fgRect.Right >= mi.Monitor.Right
                && fgRect.Bottom >= mi.Monitor.Bottom;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Queries the primary Windows 11 Taskbar bounding rectangle in WPF device-independent pixels (DIPs).
    /// Returns false if the taskbar cannot be located or is currently auto-hidden off-screen.
    /// </summary>
    public static bool TryGetTaskbarBounds(out Rect dipBounds)
    {
        dipBounds = Rect.Empty;

        IntPtr trayHwnd = FindWindow("Shell_TrayWnd", null);
        if (trayHwnd == IntPtr.Zero || !IsWindowVisible(trayHwnd))
            return false;

        if (!GetWindowRect(trayHwnd, out NativeRect rect))
            return false;

        int physW = rect.Right - rect.Left;
        int physH = rect.Bottom - rect.Top;
        if (physW < 100 || physH < 24)
            return false;

        IntPtr hMon = MonitorFromWindow(trayHwnd, MonitorDefaultToNearest);
        if (hMon != IntPtr.Zero)
        {
            var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(hMon, ref mi))
            {
                if (rect.Top >= mi.Monitor.Bottom - 8)
                    return false;
            }
        }

        double dpiScale = 1.0;
        try
        {
            uint dpi = GetDpiForWindow(trayHwnd);
            if (dpi >= 72 && dpi <= 480)
                dpiScale = dpi / 96.0;
        }
        catch { }

        dipBounds = new Rect(
            rect.Left / dpiScale,
            rect.Top / dpiScale,
            physW / dpiScale,
            physH / dpiScale);
        return true;
    }
}
