using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Config;
using EraLauncher.Core.Infrastructure;
using Microsoft.Web.WebView2.Core;

namespace EraLauncher.Host;

public partial class MainWindow : Window
{
    private readonly AppPaths _paths;
    private readonly EraServices _services;
    private bool _closed;
    internal bool IsClosed => _closed;
    private readonly RpcDispatcher _dispatcher;
    private readonly InAppBrowserController _browser;
    private string _allowedOriginPrefix = "https://app.era.local/";

    public MainWindow()
    {
        InitializeComponent();

        _paths = AppPaths.Resolve();
        _paths.EnsureDirectories();

        var services = EraServices.Create(_paths, CreateDialogs());
        _services = services;
        _dispatcher = services.Dispatcher;
        var browserDownloads = new InAppBrowserDownloads(
            BrowserDownloadsPanel, BrowserDownloadsHeader, BrowserDownloadsTitle,
            BrowserDownloadsBtn, BrowserDownloadsClearBtn, BrowserDownloadsCloseBtn, BrowserDownloadsList,
            services, _paths);
        _browser = new InAppBrowserController(
            UiRow, BrowserRow,
            BrowserPanel, BrowserToolbar, BrowserUrlBox,
            BrowserBackBtn, BrowserFwdBtn, BrowserReloadBtn,
            BrowserTranslateBtn, BrowserModeBtn, BrowserDownloadsBtn, BrowserExternalBtn, BrowserCloseBtn,
            BrowserWebView, browserDownloads, services, _paths, EmitToUi);
        _dispatcher.NotificationEmitted += (eventName, payload) => EmitToUi(eventName, payload);

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closing += OnWindowClosing;
        Application.Current.SessionEnding += OnSessionEnding;
        services.SettingsChanged += OnSettingsChanged;
        Closed += OnHostClosed;
    }

    private void EmitToUi(string eventName, object? payload)
    {
        var msg = JsonSerializer.Serialize(new { @event = eventName, data = payload }, EraJson.Web);
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (!_closed) WebView.CoreWebView2?.PostWebMessageAsString(msg);
        });
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        try
        {
            await _services.LoadSettingsAsync();
            if (_closed) return;
            var userDataDir = Path.Combine(_paths.CacheDir, "webview2");
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataDir);
            if (_closed) return;
            await WebView.EnsureCoreWebView2Async(env);
            if (_closed) return;

            if (Environment.GetCommandLineArgs() is [_, "--smoke-test"])
                WebView.CoreWebView2.NavigationCompleted += CheckSmokeUi;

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
                    _browser.HandleCommand("open", navArgs.Uri);
                }
            };

            WebView.CoreWebView2.NewWindowRequested += (_, newWinArgs) =>
            {
                newWinArgs.Handled = true;
                _browser.HandleCommand("open", newWinArgs.Uri);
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
                    if (!_closed) WebView.CoreWebView2?.PostWebMessageAsString(reply);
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
                    <h2>浮星启动器（StarEra Launcher）前端尚未构建</h2>
                    <p>请在 <code>src/EraLauncher.Web</code> 运行 <code>npm run build</code> 生成 web 产物。</p>
                    </body></html>
                    """);
            }
        }
        catch (Exception ex)
        {
            if (_closed) return;
            MessageBox.Show($"初始化 WebView2 失败（请确认系统已安装 Microsoft Edge WebView2 Runtime）：\n{ex.Message}",
                "浮星启动器", MessageBoxButton.OK, MessageBoxImage.Error);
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

}
