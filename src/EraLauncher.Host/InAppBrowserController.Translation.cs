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
                var result = await _services.TranslateWebBatchAsync(_translateTarget, texts, token);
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
}
