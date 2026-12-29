using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace EraLauncher.Host;

public partial class MainWindow : Window
{
    private Action? _showTray;
    private Action? _hideTray;
    private bool _forceClosing;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_DONOTROUND = 1;
    private const int DWMWCP_ROUND = 2;
    private const int WM_GETMINMAXINFO = 0x0024;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 0x0002;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProc);
        var tray = new TrayIconController(hwnd, RestoreFromTray, ExitFromTray);
        source?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr lParam, ref bool handled) =>
        {
            if (tray.HandleMessage(msg, lParam)) handled = true;
            return IntPtr.Zero;
        });
        _showTray = () => tray.Show();
        _hideTray = () => tray.Hide();
        Closed += (_, _) => tray.Dispose();
        ApplyDwmTheme(isDark: true);
        StateChanged += (_, _) => UpdateWindowChromeForState();
        UpdateWindowChromeForState();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_forceClosing || !_isCloseToTrayEnabled()) return;
        e.Cancel = true;
        Hide();
        _showTray?.Invoke();
    }

    private void RestoreFromTray()
    {
        _hideTray?.Invoke();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void ExitFromTray()
    {
        _forceClosing = true;
        _hideTray?.Invoke();
        Close();
    }

    private void UpdateWindowChromeForState()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var maximized = WindowState == WindowState.Maximized;
        if (hwnd != IntPtr.Zero)
        {
            var pref = maximized ? DWMWCP_DONOTROUND : DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome)
        {
            chrome.CornerRadius = maximized ? new CornerRadius(0) : new CornerRadius(16);
        }
        if (RootGrid is not null)
        {
            // Compensate invisible Win32 resize frame inset on maximized WindowChrome windows
            RootGrid.Margin = maximized ? new Thickness(7, 7, 7, 7) : new Thickness(0);
        }
    }

    private void ApplyDwmTheme(bool isDark)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var dark = isDark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            WmGetMinMaxInfo(hwnd, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref mi))
            {
                var work = mi.rcWork;
                var mon = mi.rcMonitor;
                mmi.ptMaxPosition.x = work.left - mon.left;
                mmi.ptMaxPosition.y = work.top - mon.top;
                mmi.ptMaxSize.x = work.right - work.left;
                mmi.ptMaxSize.y = work.bottom - work.top;
            }
        }
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    private void HandleWindowCommand(string action)
    {
        switch (action.ToLowerInvariant())
        {
            case "minimize":
                WindowState = WindowState.Minimized;
                break;
            case "maximize":
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                break;
            case "close":
                Close();
                break;
            case "force-close":
                _forceClosing = true;
                Close();
                break;
            case "drag":
                try
                {
                    var hwnd = new WindowInteropHelper(this).Handle;
                    ReleaseCapture();
                    SendMessage(hwnd, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
                }
                catch { }
                break;
            case "theme-dark":
                ApplyDwmTheme(true);
                _browser?.ApplyTheme(true);
                break;
            case "theme-light":
                ApplyDwmTheme(false);
                _browser?.ApplyTheme(false);
                break;
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left; public int top; public int right; public int bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}
