using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace EraLauncher.Host;

internal sealed partial class InAppBrowserController
{
    private CancellationTokenSource? _translation;
    private string? _session;
    private bool _handling;
    private int _batchId;

    private static Task<string> ReplyAsync(CoreWebView2 core, string session, int id, string payload)
        => core.ExecuteScriptAsync($"window.__eraReceiveTranslation?.('{session}',{id},{payload});");

    private void ResetTranslation()
    {
        _session = null;
        _batchId = 0;
        _handling = false;
        var previous = _translation;
        _translation = null;
        previous?.Cancel();
        previous?.Dispose();
        _translateBusy = false;
        if (!_disposed) UpdateTranslateLabels();
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!_disposed && _ready && _isOpen) _ = InjectAndApplyTranslationAsync();
    }

    private async Task InjectAndApplyTranslationAsync()
    {
        ResetTranslation();
        if (_disposed || !_initialized || !_ready || !_isOpen || _webView.CoreWebView2 is not { } core) return;
        var target = _panel.IsVisible ? _translateTarget : "off";
        var session = Guid.NewGuid().ToString("N");
        if (target != "off")
        {
            _session = session;
            _translation = new CancellationTokenSource();
        }
        try
        {
            // Install and switch in one dispatch. Each page/mode has a distinct response namespace.
            var setup = target == "off" ? "" : BrowserTranslateScript.InstallScript;
            var call = $"window.__eraSetWebTranslate?.('{target}','{_translateMode}','{session}');";
            await core.ExecuteScriptAsync(setup + "\n" + call);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            if (_session == session) ResetTranslation();
            Debug.WriteLine(ex.Message);
        }
    }

    private async Task HandleWebMessageAsync(CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_disposed || !_isOpen || !_panel.IsVisible || !_ready || _translation == null ||
            _webView.CoreWebView2 is not { } core || core.Source != args.Source) return;
        string? session = _session;
        try
        {
            var raw = args.TryGetWebMessageAsString();
            if (raw is not { Length: > 0 and <= 65536 }) return;
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (!root.TryGetProperty("session", out var stamp) || stamp.GetString() != session) return;
            var type = root.GetProperty("type").GetString();
            if (type == "era-web-translate-status")
            {
                _translateBusy = root.GetProperty("busy").ValueKind == JsonValueKind.True;
                UpdateTranslateLabels();
                return;
            }
            if (type != "era-web-translate" || _handling || _translateTarget == "off" ||
                root.GetProperty("targetLang").GetString() != _translateTarget) return;
            int id = root.GetProperty("reqId").GetInt32();
            var batch = root.GetProperty("texts");
            if (id <= _batchId || batch.GetArrayLength() is < 1 or > 24) return;
            var texts = batch.EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
            if (texts.Any(t => t.Length > 1600)) return;
            _batchId = id;
            _handling = true;
            try
            {
                var token = _translation.Token;
                string[] result;
                try { result = await _services.TranslateWebBatchAsync(_translateTarget, texts, token); }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Debug.WriteLine(ex.GetType().Name);
                    result = texts;
                }
                if (token.IsCancellationRequested || session != _session || _disposed || result.Length != texts.Length) return;
                var payload = JsonSerializer.Serialize(result);
                // Release before JS queues the next batch; no await between validation and enqueue.
                _handling = false;
                await ReplyAsync(core, session!, id, payload);
            }
            finally { if (_session == session && _batchId == id) _handling = false; }
        }
        catch (Exception ex)
        {
            // Web messages come from untrusted remote documents, never dispatch them as launcher RPC.
            Debug.WriteLine(ex.GetType().Name);
        }
    }

    private string Say(string cn, string tw, string en) =>
        _services.UiLanguage switch { "zh-TW" => tw, "en-US" => en, _ => cn };

    internal void SetLanguage(string lang)
    {
        _backBtn.ToolTip = Say("后退", "上一頁", "Back");
        _fwdBtn.ToolTip = Say("前进", "下一頁", "Forward");
        _reloadBtn.ToolTip = Say("刷新", "重新整理", "Reload");
        _translateBtn.ToolTip = Say("切换翻译语言", "切換翻譯語言", "Switch translation language");
        _modeBtn.ToolTip = Say("切换显示方式", "切換顯示方式", "Change translation mode");
        _downloadsBtn.ToolTip = Say("网页下载管理", "網頁下載管理", "Manage downloads");
        _externalBtn.ToolTip = _externalBtn.Content = Say("外部打开", "外部開啟", "Open externally");
        _closeBtn.Content = Say("关闭网页", "關閉網頁", "Close");
        _closeBtn.ToolTip = Say("关闭网页并取消下载", "關閉網頁並取消下載", "Close page and cancel downloads");
        UpdateTranslateLabels();
        _downloads.SetLanguage(lang);
    }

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
