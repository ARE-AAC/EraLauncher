using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace EraLauncher.Host;

public partial class MainWindow : Window, IDisposable
{
    private TrayIconController? _tray;
    private bool _forceClosing;
    private bool _sessionEnding;
    private bool _draining;
    private bool _drained;
    private readonly System.Threading.CancellationTokenSource _lifetime = new();
    private readonly HashSet<Task> _calls = [];

    internal string Say(string cn, string tw, string en) =>
        _services.UiLanguage switch { "zh-TW" => tw, "en-US" => en, _ => cn };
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
        var tray = _tray = new TrayIconController(hwnd, RestoreFromTray, ExitFromTray);
        tray.SetLanguage(_services.UiLanguage);
        source?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr lParam, ref bool handled) =>
        {
            if (tray.HandleMessage(msg, lParam)) handled = true;
            return IntPtr.Zero;
        });
        ApplyDwmTheme(isDark: true);
        StateChanged += (_, _) => UpdateWindowChromeForState();
        UpdateWindowChromeForState();
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs args)
    {
        _sessionEnding = _forceClosing = true;
        _lifetime.Cancel();
    }

    private void OnHostClosed(object? sender, EventArgs args)
    {
        Dispose();
        if (Application.Current is { } app && !app.Dispatcher.HasShutdownStarted)
            app.Shutdown(0);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || _closed) return;
        _closed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        if (Application.Current is { } app) app.SessionEnding -= OnSessionEnding;
        _services.SettingsChanged -= OnSettingsChanged;
        try { _tray?.Dispose(); } catch { }
        try { _browser.Dispose(); } catch { }
        try { WebView.Dispose(); } catch { }
        try { _services.Dispose(); } catch { }
    }

    private void OnSettingsChanged() => Dispatcher.InvokeAsync(() =>
    {
        if (_closed) return;
        _tray?.SetLanguage(_services.UiLanguage);
        _browser.SetLanguage(_services.UiLanguage);
        if (!IsVisible && IsLoaded && !_services.CloseToTrayEnabled) RestoreFromTray();
    });

    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_sessionEnding || _drained) return;
        if (!_forceClosing && _services.CloseToTrayEnabled && _tray?.Show() == true)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        e.Cancel = true;
        if (_draining) return;
        _draining = _forceClosing = true;
        _lifetime.Cancel();
        _dispatcher.CancelLocalization();
        _dispatcher.CancelPackTask();
        // Do not re-enter Closing synchronously, even when no work is pending.
        await Task.Yield();
        if (_closed) return;
        try
        {
            var drain = Task.WhenAll(_calls.Append(_browser.DrainAsync()));
            var finished = await Task.WhenAny(drain, Task.Delay(TimeSpan.FromSeconds(5)));
            if (finished == drain) await drain;
            else System.Diagnostics.Trace.TraceWarning("Window close drain timed out after 5s.");
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
        _drained = true;
        if (!_closed) Close();
    }

    internal void RestoreFromTray()
    {
        if (_closed || _forceClosing) return;
        _tray?.Hide();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        if (BrowserPanel.IsVisible) BrowserWebView.Focus();
        else WebView.Focus();
    }

    private void ExitFromTray()
    {
        _forceClosing = true;
        _tray?.Hide();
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
