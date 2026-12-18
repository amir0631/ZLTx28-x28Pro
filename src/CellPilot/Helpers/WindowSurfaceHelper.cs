using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace CellPilot.Helpers;

/// <summary>
/// Manages Windows 11 DWM surface presentation for Material 3 Expressive windows:
/// optional live desktop background blur (toggleable ON/OFF), native anti-aliased rounded corners,
/// immersive Dark/Light backdrop sync, Alt-Tab exclusion, and Windows theme detection.
/// </summary>
public static class WindowSurfaceHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaSystemBackdropType = 38;

    private const int DwmwcpRound = 2;
    private const uint DwmwaColorNone = 0xFFFFFFFE;
    private const int DwmSbtNone = 1;
    private const int DwmSbtTransientBackdrop = 3; // Live Windows 11 desktop blur

    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    private enum AccentState
    {
        Disabled = 0,
        EnableBlurBehind = 3,
        EnableTransientBlur = 4
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public AccentState AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins pMarInset);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    public static void ApplyMaterialBackdrop(Window window, bool isDark, bool enableBlur, bool hideFromAltTab = false)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        // Allow WPF transparent surface + opacity slider to blend smoothly with desktop/blur
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is HwndTarget target)
        {
            target.BackgroundColor = Colors.Transparent;
        }

        // Extend DWM frame across full client area for clean transparency & native shadow
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

        // Sync dark/light immersive mode so backdrop tint matches active Material 3 theme
        int darkFlag = isDark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkFlag, sizeof(int));

        // Crisp native Windows 11 anti-aliased rounded corners & shadow
        int corner = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));

        // Remove harsh default OS border
        uint noBorder = DwmwaColorNone;
        _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref noBorder, sizeof(uint));

        // Toggle real live desktop background blur ON or OFF
        int backdrop = enableBlur ? DwmSbtTransientBackdrop : DwmSbtNone;
        int hr = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
        if (hr != 0)
        {
            TryApplyLegacyBlur(hwnd, isDark, enableBlur);
        }

        if (hideFromAltTab)
        {
            int exStyle = GetWindowLong(hwnd, GwlExStyle);
            if ((exStyle & WsExToolWindow) == 0)
                SetWindowLong(hwnd, GwlExStyle, exStyle | WsExToolWindow);
        }
    }

    private static void TryApplyLegacyBlur(IntPtr hwnd, bool isDark, bool enableBlur)
    {
        try
        {
            uint tint = isDark ? 0x261B1C22u : 0x38F5F6FCu;
            var accent = new AccentPolicy
            {
                AccentState = enableBlur ? AccentState.EnableTransientBlur : AccentState.Disabled,
                AccentFlags = enableBlur ? 2 : 0,
                GradientColor = enableBlur ? tint : 0u
            };

            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = 19, // WCA_ACCENT_POLICY
                    SizeOfData = size,
                    Data = ptr
                };
                _ = SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch { }
    }

    public static bool IsWindowsLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
                return value != 0;
        }
        catch { }
        return false;
    }

    public static bool IsWindowsTaskbarLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int value)
                return value != 0;
        }
        catch { }
        return IsWindowsLightTheme();
    }
}
