using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Config;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace EraLauncher.Host;

internal sealed partial class InAppBrowserController : IDisposable
{
    private readonly RowDefinition _uiRow;
    private readonly RowDefinition _browserRow;
    private readonly Grid _panel;
    private readonly Border _toolbar;
    private readonly TextBox _urlBox;
    private readonly Button _backBtn;
    private readonly Button _fwdBtn;
    private readonly Button _reloadBtn;
    private readonly Button _translateBtn;
    private readonly Button _modeBtn;
    private readonly Button _downloadsBtn;
    private readonly Button _externalBtn;
    private readonly Button _closeBtn;
    private readonly WebView2 _webView;
    private readonly InAppBrowserDownloads _downloads;
    private readonly EraServices _services;
    private readonly AppPaths _paths;
    private readonly Action<string, object> _emit;

    private CoreWebView2Environment? _env;
    private bool _initialized;
    private Task? _initialization;
    private int _openTicket;
    private ulong _navigation;
    private bool _ready;
    private bool _disposed;
    private bool _isOpen;
    private string _currentUrl = "";
    private string _currentTitle = "";
    private string _translateTarget = "off"; // off | zh-CN | zh-TW | en-US
    private string _translateMode = "bilingual"; // bilingual | replace
    private bool _translateBusy;

    internal InAppBrowserController(
        RowDefinition uiRow, RowDefinition browserRow,
        Grid panel, Border toolbar, TextBox urlBox,
        Button backBtn, Button fwdBtn, Button reloadBtn,
        Button translateBtn, Button modeBtn, Button downloadsBtn, Button externalBtn, Button closeBtn,
        WebView2 webView, InAppBrowserDownloads downloads, EraServices services, AppPaths paths, Action<string, object> emit)
    {
        _uiRow = uiRow;
        _browserRow = browserRow;
        _panel = panel;
        _toolbar = toolbar;
        _urlBox = urlBox;
        _backBtn = backBtn;
        _fwdBtn = fwdBtn;
        _reloadBtn = reloadBtn;
        _translateBtn = translateBtn;
        _modeBtn = modeBtn;
        _downloadsBtn = downloadsBtn;
        _externalBtn = externalBtn;
        _closeBtn = closeBtn;
        _webView = webView;
        _downloads = downloads;
        _services = services;
        _paths = paths;
        _emit = emit;

        _backBtn.Click += (_, _) => { if (_webView.CoreWebView2?.CanGoBack == true) _webView.CoreWebView2.GoBack(); };
        _fwdBtn.Click += (_, _) => { if (_webView.CoreWebView2?.CanGoForward == true) _webView.CoreWebView2.GoForward(); };
        _reloadBtn.Click += (_, _) => _webView.CoreWebView2?.Reload();
        _translateBtn.Click += (_, _) => CycleTranslateTarget();
        _modeBtn.Click += (_, _) => ToggleTranslateMode();
        _externalBtn.Click += (_, _) => OpenCurrentExternally();
        _closeBtn.Click += (_, _) => Close();
        _urlBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            var raw = _urlBox.Text.Trim();
            if (!raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !raw.Contains("://", StringComparison.Ordinal))
                raw = "https://" + raw;
            if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                _ = OpenAsync(uri.AbsoluteUri);
        };
        _panel.IsVisibleChanged += VisibilityChanged;
        UpdateTranslateLabels();
        ApplyTheme(true);
    }

    internal void HandleCommand(string action, string? url)
    {
        if (_disposed) return;
        switch (action)
        {
            case "open":
                if (!string.IsNullOrWhiteSpace(url)) _ = OpenAsync(url);
                break;
            case "show":
                if (_isOpen) Show();
                break;
            case "hide":
                Hide();
                break;
            case "close":
                Close();
                break;
        }
    }

    private async Task EnsureInitAsync()
    {
        if (_initialized) return;
        var dataDir = Path.Combine(_paths.CacheDir, "webview2-browser");
        _env ??= await CoreWebView2Environment.CreateAsync(userDataFolder: dataDir);
        if (_disposed) return;
        await _webView.EnsureCoreWebView2Async(_env);
        if (_disposed) return;
        var core = _webView.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.NavigationStarting += (_, args) =>
        {
            if (args.Uri != "about:blank" && !IsWebPage(args.Uri))
            {
                args.Cancel = true;
                return;
            }
            _ready = false;
            _navigation = args.NavigationId;
            ResetTranslation();
        };
        core.Settings.IsStatusBarEnabled = true;

        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
                core.Navigate(u.AbsoluteUri);
        };
        core.SourceChanged += (_, _) =>
        {
            if (!_isOpen || _disposed) return;
            _currentUrl = core.Source ?? "";
            _urlBox.Text = _currentUrl;
            _backBtn.IsEnabled = core.CanGoBack;
            _fwdBtn.IsEnabled = core.CanGoForward;
            EmitState();
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            if (!_isOpen || _disposed) return;
            _currentTitle = core.DocumentTitle ?? "";
            EmitState();
        };
        core.NavigationCompleted += async (_, args) =>
        {
            if (_disposed || !_isOpen || args.NavigationId != _navigation) return;
            _ready = args.IsSuccess && IsWebPage(core.Source);
            _backBtn.IsEnabled = core.CanGoBack;
            _fwdBtn.IsEnabled = core.CanGoForward;
            if (_translateTarget != "off") await InjectAndApplyTranslationAsync();
        };
        core.WebMessageReceived += (_, args) => _ = HandleWebMessageAsync(args);
        _downloads.Attach(core);
        _initialized = true;
    }

    private static bool IsWebPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    private async Task OpenAsync(string url)
    {
        if (_disposed || !IsWebPage(url)) return;
        int ticket = ++_openTicket;
        try
        {
            await (_initialization ??= EnsureInitAsync());
            if (_disposed || ticket != _openTicket) return;
            _ready = false;
            _isOpen = true;
            _currentUrl = url;
            _urlBox.Text = url;
            SetBrowserVisible(true);
            _webView.CoreWebView2.Navigate(url);
            EmitState();
        }
        catch
        {
            if (_disposed || ticket != _openTicket) return;
            if (!_initialized) _initialization = null;
            Close();
            OpenExternally(url);
        }
    }

    private void SetBrowserVisible(bool visible)
    {
        if (visible)
        {
            // Separate non-overlapping Grid rows completely eliminate WPF WebView2 HwndHost airspace overlap
            _uiRow.Height = new GridLength(60, GridUnitType.Pixel);
            _browserRow.Height = new GridLength(1, GridUnitType.Star);
            _panel.Visibility = Visibility.Visible;
            _webView.Focus();
        }
        else
        {
            if (_panel.IsKeyboardFocusWithin) Keyboard.ClearFocus();
            _panel.Visibility = Visibility.Collapsed;
            _browserRow.Height = new GridLength(0, GridUnitType.Pixel);
            _uiRow.Height = new GridLength(1, GridUnitType.Star);
        }
    }

    private void Show()
    {
        if (!_isOpen) return;
        SetBrowserVisible(true);
        EmitState();
    }

    private void Hide()
    {
        if (_panel.Visibility == Visibility.Visible)
        {
            SetBrowserVisible(false);
            EmitState();
        }
    }

    private void Close()
    {
        ++_openTicket;
        _isOpen = false;
        _ready = false;
        ResetTranslation();
        _currentUrl = "";
        _currentTitle = "";
        SetBrowserVisible(false);
        if (_initialized && _webView.CoreWebView2 != null)
        {
            _webView.CoreWebView2.Stop();
            _webView.CoreWebView2.Navigate("about:blank");
        }
        EmitState();
    }

    private void OpenCurrentExternally()
    {
        if (!string.IsNullOrWhiteSpace(_currentUrl)) OpenExternally(_currentUrl);
    }

    private static void OpenExternally(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
    }

    private void CycleTranslateTarget()
    {
        _translateTarget = _translateTarget switch
        {
            "off" => "zh-CN",
            "zh-CN" => "zh-TW",
            "zh-TW" => "en-US",
            _ => "off"
        };
        UpdateTranslateLabels();
        _ = InjectAndApplyTranslationAsync();
    }

    private void ToggleTranslateMode()
    {
        _translateMode = _translateMode == "bilingual" ? "replace" : "bilingual";
        UpdateTranslateLabels();
        if (_translateTarget != "off") _ = InjectAndApplyTranslationAsync();
    }

    private void UpdateTranslateLabels()
    {
        var baseLabel = _translateTarget switch
        {
            "zh-CN" => "译: 简中",
            "zh-TW" => "译: 繁中",
            "en-US" => "Tr: EN",
            _ => "自动翻译: 关"
        };
        _translateBtn.Content = _translateBusy && _translateTarget != "off" ? baseLabel + " …" : baseLabel;
        _modeBtn.Content = _translateMode == "bilingual" ? "双语" : "替换";
        _modeBtn.Visibility = _translateTarget == "off" ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _panel.IsVisibleChanged -= VisibilityChanged;
        ResetTranslation();
        _webView.Dispose();
    }

    internal void ApplyTheme(bool isDark)
    {
        var barBg = isDark ? Color.FromRgb(18, 22, 34) : Color.FromRgb(244, 245, 251);
        var border = isDark ? Color.FromRgb(44, 52, 74) : Color.FromRgb(220, 224, 238);
        var inputBg = isDark ? Color.FromRgb(28, 34, 52) : Colors.White;
        var fg = isDark ? Color.FromRgb(236, 240, 250) : Color.FromRgb(28, 32, 46);
        _toolbar.Background = new SolidColorBrush(barBg);
        _toolbar.BorderBrush = new SolidColorBrush(border);
        _urlBox.Background = new SolidColorBrush(inputBg);
        _urlBox.Foreground = new SolidColorBrush(fg);
        _urlBox.BorderBrush = new SolidColorBrush(border);
        foreach (var b in new[] { _backBtn, _fwdBtn, _reloadBtn, _translateBtn, _modeBtn, _downloadsBtn, _externalBtn, _closeBtn })
        {
            b.Background = new SolidColorBrush(inputBg);
            b.Foreground = new SolidColorBrush(fg);
            b.BorderBrush = new SolidColorBrush(border);
        }
        _downloads.ApplyTheme(isDark);
    }

    internal void SetLanguage(string lang) => _downloads.SetLanguage(lang);

    private void EmitState()
    {
        _emit("browser.state", new
        {
            open = _isOpen,
            visible = _panel.Visibility == Visibility.Visible,
            url = _currentUrl,
            title = _currentTitle
        });
    }
}
