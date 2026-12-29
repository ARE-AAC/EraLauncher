using System.Runtime.InteropServices;

namespace EraLauncher.Host;

/// <summary>
/// Pure Win32 system tray icon controller (<c>Shell_NotifyIconW</c> + native popup menu)
/// so the WPF host supports user-selectable close-to-tray background mode without pulling in WinForms.
/// </summary>
internal sealed class TrayIconController : IDisposable
{
    private const uint TrayIconId = 0x4552;
    private const int WM_APP_TRAY = 0x8000 + 0x42;
    private const int WM_NULL = 0x0000;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;
    private const uint NIIF_INFO = 0x00000001;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_NONOTIFY = 0x0080;
    private const uint TPM_RETURNCMD = 0x0100;

    private const uint CMD_RESTORE = 1001;
    private const uint CMD_EXIT = 1002;

    private readonly IntPtr _hwnd;
    private readonly Action _onRestore;
    private readonly Action _onExit;
    private readonly uint _taskbarCreatedMsg;
    private IntPtr _hIcon;
    private bool _visible;
    private bool _balloonShown;
    private bool _disposed;

    public TrayIconController(IntPtr hwnd, Action onRestore, Action onExit)
    {
        _hwnd = hwnd;
        _onRestore = onRestore;
        _onExit = onExit;
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");
        _hIcon = LoadAppIcon();
    }

    private TrayLabels _labels = TrayLabels.For("zh-CN");

    public void SetLanguage(string language)
    {
        var next = TrayLabels.For(language);
        if (next == _labels) return;
        _labels = next;
        if (_visible && !Show(false)) _onRestore();
    }

    public bool Show(bool showHintOnce = true)
    {
        if (_disposed || _hwnd == IntPtr.Zero || _hIcon == IntPtr.Zero) return false;
        var data = BuildBaseData();
        var cmd = _visible ? NIM_MODIFY : NIM_ADD;
        if (showHintOnce && !_balloonShown)
        {
            data.uFlags |= NIF_INFO;
            data.szInfoTitle = _labels.Title;
            data.szInfo = _labels.Hint;
            data.dwInfoFlags = NIIF_INFO;
            data.uTimeoutOrVersion = 3000;
        }
        if (!Shell_NotifyIconW(cmd, ref data)) return false;
        _balloonShown |= showHintOnce;
        _visible = true;
        return true;
    }

    public void Hide()
    {
        if (!_visible || _hwnd == IntPtr.Zero) return;
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId
        };
        _ = Shell_NotifyIconW(NIM_DELETE, ref data);
        _visible = false;
    }

    public bool HandleMessage(int msg, IntPtr lParam)
    {
        if (_disposed) return false;

        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg && _visible)
        {
            _visible = false;
            if (!Show(showHintOnce: false)) _onRestore();
            return false;
        }

        if (!_visible || msg != WM_APP_TRAY) return false;

        var mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
        switch (mouseMsg)
        {
            case WM_LBUTTONUP:
            case WM_LBUTTONDBLCLK:
                _onRestore();
                return true;
            case WM_RBUTTONUP:
            case WM_CONTEXTMENU:
                ShowContextMenu();
                return true;
            default:
                return false;
        }
    }

    private void ShowContextMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            _ = AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_RESTORE), _labels.Restore);
            _ = AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            _ = AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_EXIT), _labels.Exit);

            _ = SetForegroundWindow(_hwnd);
            if (!GetCursorPos(out var pt)) return;
            var selected = TrackPopupMenuEx(
                menu,
                TPM_RIGHTBUTTON | TPM_NONOTIFY | TPM_RETURNCMD,
                pt.x, pt.y, _hwnd, IntPtr.Zero);
            _ = PostMessageW(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

            if (selected == CMD_RESTORE) _onRestore();
            else if (selected == CMD_EXIT) _onExit();
        }
        finally
        {
            _ = DestroyMenu(menu);
        }
    }

    private NOTIFYICONDATAW BuildBaseData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = TrayIconId,
        uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = _hIcon,
        szTip = _labels.Tip
    };

    private static IntPtr LoadAppIcon()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                var buf = new char[Math.Max(260, exePath.Length + 1)];
                exePath.CopyTo(0, buf, 0, exePath.Length);
                ushort index = 0;
                var icon = ExtractAssociatedIconW(IntPtr.Zero, buf, ref index);
                if (icon != IntPtr.Zero) return icon;
            }
        }
        catch { }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Hide();
        if (_hIcon != IntPtr.Zero)
        {
            _ = DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractAssociatedIconW(IntPtr hInst, [In, Out] char[] lpIconPath, ref ushort lpiIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }
}
