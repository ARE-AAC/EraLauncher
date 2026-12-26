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
using EraLauncher.Core.Discover;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Modpacks;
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

    private static readonly JsonSerializerOptions NotifyJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly AppPaths _paths;
    private readonly HttpClient _http;
    private readonly RpcDispatcher _dispatcher;

    public MainWindow()
    {
        InitializeComponent();

        _paths = AppPaths.Resolve();
        _paths.EnsureDirectories();

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        var configStore = new ConfigStore(_paths);
        var instanceManager = new InstanceManager(_paths);
        var casStore = new CasAssetStore(_paths.StoreDir);
        var accountStore = new AccountStore(_paths);
        var authService = new AuthService(accountStore, configStore, _http);
        var javaService = new JavaDiscoveryService(_paths, _http);
        var launchService = new GameLaunchService(_paths, javaService);
        var modpackImporter = new ModpackImporter(_paths, casStore, instanceManager, _http);
        var hashLookup = new ModHashLookupClient(_paths, _http);
        var modpackExporter = new ModpackExporter(hashLookup);
        var skinService = new SkinService(_paths, accountStore, _http);
        var discoverService = new DiscoverService(_http);
        var newsService = new NewsService(_paths, configStore, _http);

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
            dialogs: dialogHooks);

        _dispatcher.NotificationEmitted += (eventName, payload) =>
        {
            var msg = JsonSerializer.Serialize(new { @event = eventName, data = payload }, NotifyJsonOptions);
            Dispatcher.BeginInvoke(() =>
            {
                try { WebView.CoreWebView2?.PostWebMessageAsString(msg); } catch { }
            });
        };

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var dark = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        var round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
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
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = true;

            WebView.CoreWebView2.WebMessageReceived += async (_, args) =>
            {
                var raw = args.TryGetWebMessageAsString();
                if (string.IsNullOrWhiteSpace(raw)) return;
                var reply = await Task.Run(() => _dispatcher.DispatchAsync(raw));
                _ = Dispatcher.BeginInvoke(() =>
                {
                    try { WebView.CoreWebView2?.PostWebMessageAsString(reply); } catch { }
                });
            };

            var devUrl = Environment.GetEnvironmentVariable("ERA_DEV_URL");
            if (!string.IsNullOrWhiteSpace(devUrl))
            {
                WebView.CoreWebView2.Navigate(devUrl);
                return;
            }

            var webDir = ResolveWebDistDir();
            if (Directory.Exists(webDir) && File.Exists(Path.Combine(webDir, "index.html")))
            {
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

    private string ResolveWebDistDir()
    {
        var besideExe = _paths.WebDir;
        if (Directory.Exists(besideExe) && File.Exists(Path.Combine(besideExe, "index.html")))
            return besideExe;

        // Dev fallback: walk up from bin/Debug/net8.0-windows to src/EraLauncher.Web/dist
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
                try { DragMove(); } catch { }
                break;
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
