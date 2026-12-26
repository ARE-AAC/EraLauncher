using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Config;
using EraLauncher.Core.Diagnostics;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.Multiplayer;
using EraLauncher.Core.News;
using EraLauncher.Core.Skins;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace EraLauncher.Host;

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int WM_GETMINMAXINFO = 0x0024;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 0x0002;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    private static readonly JsonSerializerOptions NotifyJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly AppPaths _paths;
    private readonly HttpClient _apiHttp;
    private readonly HttpClient _downloadHttp;
    private readonly TerracottaService _terracotta;
    private readonly RpcDispatcher _dispatcher;
    private string _allowedOriginPrefix = "https://app.era.local/";

    public MainWindow()
    {
        InitializeComponent();

        _paths = AppPaths.Resolve();
        _paths.EnsureDirectories();

        _apiHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        _downloadHttp = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        var configStore = new ConfigStore(_paths);
        var instanceManager = new InstanceManager(_paths);
        var casStore = new CasAssetStore(_paths.StoreDir);
        var accountStore = new AccountStore(_paths);
        var authService = new AuthService(accountStore, configStore, _apiHttp);
        var javaService = new JavaDiscoveryService(_paths, _downloadHttp);
        var launchService = new GameLaunchService(_paths, javaService, configStore, _downloadHttp);
        var modpackImporter = new ModpackImporter(_paths, casStore, instanceManager, _downloadHttp);
        var hashLookup = new ModHashLookupClient(_paths, _apiHttp);
        var modpackExporter = new ModpackExporter(hashLookup);
        var skinService = new SkinService(_paths, accountStore, _downloadHttp);
        var discoverService = new DiscoverService(_apiHttp);
        var newsService = new NewsService(_paths, configStore, _apiHttp);
        _terracotta = new TerracottaService(_paths, _downloadHttp);
        var crashAnalyzer = new CrashAnalyzerService();

        var dialogHooks = new NativeDialogHooks
        {
            PickFileAsync = (title, filter) => Dispatcher.InvokeAsync(() =>
            {
                var dlg = new OpenFileDialog { Title = title, Filter = filter };
                return dlg.ShowDialog(this) == true ? dlg.FileName : null;
            }).Task,
            PickFolderAsync = title => Dispatcher.InvokeAsync(() =>
            {
                var dlg = new OpenFolderDialog { Title = title };
                return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
            }).Task,
            SaveFileAsync = (title, defaultName, filter) => Dispatcher.InvokeAsync(() =>
            {
                var dlg = new SaveFileDialog { Title = title, FileName = defaultName, Filter = filter };
                return dlg.ShowDialog(this) == true ? dlg.FileName : null;
            }).Task,
            WindowCommand = action => Dispatcher.Invoke(() => HandleWindowCommand(action))
        };

        _dispatcher = new RpcDispatcher(
            _paths, configStore, instanceManager, accountStore, authService,
            javaService, launchService, modpackImporter, modpackExporter,
            skinService, discoverService, newsService,
            dialogs: dialogHooks,
            downloadHttp: _downloadHttp,
            terracotta: _terracotta,
            crashAnalyzer: crashAnalyzer);

        _dispatcher.NotificationEmitted += (eventName, payload) =>
        {
            var msg = JsonSerializer.Serialize(new { @event = eventName, data = payload }, NotifyJsonOptions);
            _ = Dispatcher.BeginInvoke(() =>
            {
                try { WebView.CoreWebView2?.PostWebMessageAsString(msg); } catch { }
            });
        };

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _dispatcher.CancelLocalization();
            _dispatcher.CancelPackTask();
            _ = _terracotta.ShutdownAsync();
            _terracotta.Dispose();
            _apiHttp.Dispose();
            _downloadHttp.Dispose();
        };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        ApplyDwmTheme(isDark: true);
        var round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    private void ApplyDwmTheme(bool isDark)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var dark = isDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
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
                mmi.ptMaxPosition.x = Math.Abs(work.left - mon.left);
                mmi.ptMaxPosition.y = Math.Abs(work.top - mon.top);
                mmi.ptMaxSize.x = Math.Abs(work.right - work.left);
                mmi.ptMaxSize.y = Math.Abs(work.bottom - work.top);
            }
        }
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var userDataDir = Path.Combine(_paths.CacheDir, "webview2");
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataDir);
            await WebView.EnsureCoreWebView2Async(env);

            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
#if DEBUG
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = true;
#else
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
#endif

            // Enforce strict origin isolation: prevent external navigations from holding RPC access
            WebView.CoreWebView2.NavigationStarting += (_, navArgs) =>
            {
                if (!navArgs.Uri.StartsWith(_allowedOriginPrefix, StringComparison.OrdinalIgnoreCase) &&
                    !navArgs.Uri.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    navArgs.Cancel = true;
                    TryOpenHttpsBrowser(navArgs.Uri);
                }
            };

            WebView.CoreWebView2.NewWindowRequested += (_, newWinArgs) =>
            {
                newWinArgs.Handled = true;
                TryOpenHttpsBrowser(newWinArgs.Uri);
            };

            WebView.CoreWebView2.WebMessageReceived += async (_, args) =>
            {
                // Verify origin before touching RpcDispatcher
                if (string.IsNullOrWhiteSpace(args.Source) ||
                    !args.Source.StartsWith(_allowedOriginPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var raw = args.TryGetWebMessageAsString();
                if (string.IsNullOrWhiteSpace(raw)) return;
                var reply = await Task.Run(() => _dispatcher.DispatchAsync(raw));
                _ = Dispatcher.BeginInvoke(() =>
                {
                    try { WebView.CoreWebView2?.PostWebMessageAsString(reply); } catch { }
                });
            };

#if DEBUG
            var devUrl = Environment.GetEnvironmentVariable("ERA_DEV_URL");
            if (!string.IsNullOrWhiteSpace(devUrl) &&
                Uri.TryCreate(devUrl, UriKind.Absolute, out var devUri) &&
                devUri.IsLoopback)
            {
                _allowedOriginPrefix = devUri.GetLeftPart(UriPartial.Authority) + "/";
                WebView.CoreWebView2.Navigate(devUrl);
                return;
            }
#endif

            var webDir = ResolveWebDistDir();
            if (Directory.Exists(webDir) && File.Exists(Path.Combine(webDir, "index.html")))
            {
                _allowedOriginPrefix = "https://app.era.local/";
                WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "app.era.local",
                    webDir,
                    CoreWebView2HostResourceAccessKind.Allow);
                WebView.CoreWebView2.Navigate("https://app.era.local/index.html");
            }
            else
            {
                WebView.NavigateToString("""
                    <html><body style="background:#0D0F14;color:#E8EAF0;font-family:Segoe UI,Microsoft YaHei;padding:48px;">
                    <h2>Era Launcher 前端尚未构建</h2>
                    <p>请在 <code>src/EraLauncher.Web</code> 运行 <code>npm run build</code> 生成 web 产物。</p>
                    </body></html>
                    """);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"初始化 WebView2 失败（请确认系统已安装 Microsoft Edge WebView2 Runtime）：\n{ex.Message}",
                "Era Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void TryOpenHttpsBrowser(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
        }
    }

    private string ResolveWebDistDir()
    {
        var besideExe = _paths.WebDir;
        if (Directory.Exists(besideExe) && File.Exists(Path.Combine(besideExe, "index.html")))
            return besideExe;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "src", "EraLauncher.Web", "dist");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "index.html")))
                return candidate;
            var sibling = Path.Combine(dir.FullName, "EraLauncher.Web", "dist");
            if (Directory.Exists(sibling) && File.Exists(Path.Combine(sibling, "index.html")))
                return sibling;
            dir = dir.Parent;
        }

        return besideExe;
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
                break;
            case "theme-light":
                ApplyDwmTheme(false);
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
