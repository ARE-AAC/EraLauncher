using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using EraLauncher.Core.Infrastructure;
using Microsoft.Web.WebView2.Core;

namespace EraLauncher.Host;

internal sealed partial class InAppBrowserDownloads
{
    private readonly Dictionary<BrowserDownloadEntry, (TextBlock Label, ProgressBar Bar)> _rows = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly HashSet<Task> _actions = [];
    private readonly CancellationTokenSource _stop = new();
    private CoreWebView2? _core;
    private bool _disposed;
    private bool _closing;

    internal void Attach(CoreWebView2 core)
    {
        if (_disposed || _core != null) return;
        _core = core;
        core.DownloadStarting += OnDownloadStarting;
        _timer.Tick += Sample;
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs args)
    {
        if (_closing || _disposed) { args.Cancel = true; return; }
        try
        {
            var active = _items.Where(i => i.Operation != null || i.Busy).Select(i => i.FilePath);
            var dest = BrowserDownloadStore.ResolveDestination(args.ResultFilePath, active);
            args.ResultFilePath = dest;
            args.Handled = true;
            var op = args.DownloadOperation;
            op.StateChanged += StateChanged;
            _items.Insert(0, new BrowserDownloadEntry
            {
                FileName = Path.GetFileName(dest), FilePath = dest,
                SourceUrl = BrowserDownloads.Origin(op.Uri), Operation = op
            });
            _panel.Visibility = Visibility.Visible;
            _timer.Start();
            Refresh();
        }
        catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or COMException or UnauthorizedAccessException)
        {
            args.Cancel = true;
            Trace.TraceWarning(e.Message);
        }
    }

    // Sample COM on the dispatcher, never rebuild the tree on each byte event.
    private void Sample(object? sender, EventArgs args)
    {
        if (_disposed || !_panel.IsVisible) return;
        foreach (var (item, row) in _rows)
        {
            if (item.Operation is not { } op) continue;
            try
            {
                var received = op.BytesReceived;
                var total = op.TotalBytesToReceive is > 0 and <= long.MaxValue ? (long)op.TotalBytesToReceive : 0L;
                if (item.ReceivedBytes == received && item.TotalBytes == total) continue;
                item.ReceivedBytes = received;
                item.TotalBytes = total > 0 ? total : null;
                row.Label.Text = BrowserDownloadStore.FormatProgress(received, item.TotalBytes,
                    _lang.StartsWith("en", StringComparison.OrdinalIgnoreCase), _lang == "zh-TW");
                row.Bar.IsIndeterminate = total <= 0;
                row.Bar.Value = total > 0 ? Math.Clamp(received * 100d / (double)total, 0, 100) : 0;
            }
            catch (COMException e) { Trace.TraceWarning(e.Message); }
        }
    }

    private void StateChanged(object? sender, object args)
    {
        if (_disposed || sender is not CoreWebView2DownloadOperation op) return;
        var item = _items.Find(i => i.Operation == op);
        if (item == null) return;
        try
        {
            if (op.State == CoreWebView2DownloadState.InProgress) return;
            item.ReceivedBytes = op.BytesReceived;
            item.State = op.State == CoreWebView2DownloadState.Completed ? "completed" :
                op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? "cancelled" : "interrupted";
        }
        catch (COMException) { item.State = "interrupted"; }
        Detach(item, false);
        Refresh();
    }

    private void Detach(BrowserDownloadEntry item, bool cancel)
    {
        if (item.Operation is not { } op) return;
        item.Operation = null;
        try { op.StateChanged -= StateChanged; }
        catch (COMException e) { Trace.TraceWarning(e.Message); }
        if (!cancel) return;
        item.State = "cancelled";
        try { op.Cancel(); }
        catch (COMException e) { Trace.TraceWarning(e.Message); }
    }

    private void Refresh()
    {
        int finished = 0;
        _items.RemoveAll(i => i.Operation == null && !i.Busy && ++finished > 40);
        if (_items.All(i => i.Operation == null)) _timer.Stop();
        BrowserDownloadStore.Save(_paths, _items);
        UpdateLabels();
        RenderList();
    }

    internal void CancelDownloads()
    {
        foreach (var item in _items) Detach(item, true);
        Refresh();
    }

    internal Task DrainAsync()
    {
        _closing = true;
        _stop.Cancel();
        CancelDownloads();
        return Task.WhenAll(_actions);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Cancel();
        _timer.Stop();
        _timer.Tick -= Sample;
        CancelDownloads();
        if (_core != null) _core.DownloadStarting -= OnDownloadStarting;
        _core = null;
        _rows.Clear();
        _stop.Dispose();
    }

    private async void StartAction(BrowserDownloadEntry item, bool install)
    {
        if (_disposed || _closing || item.Busy || item.State != "completed") return;
        var task = RunActionAsync(item, install);
        _actions.Add(task);
        try { await task; }
        finally { _actions.Remove(task); }
    }

    private async Task RunActionAsync(BrowserDownloadEntry item, bool install)
    {
        string Say(string cn, string tw, string en) => _lang switch { "zh-TW" => tw, "en-US" => en, _ => cn };
        item.Busy = true;
        item.NoteIsError = false;
        item.StatusNote = Say("处理中…", "處理中…", "Working…");
        RenderList();
        var target = _services.ActiveInstanceId;
        var token = _stop.Token;
        try
        {
            BrowserDownloadStore.CheckFile(item);
            if (install)
            {
                var outcome = await Task.Run(() => _services.InstallDownloadAsync(item.FilePath, target, token), token);
                item.NoteIsError = !outcome.Ok;
                item.StatusNote = outcome.Message;
            }
            else
            {
                var saved = await Task.Run(() => _services.SaveDownloadToVault(item.FilePath, item.SourceUrl), token);
                item.StatusNote = Say("已存入资源库", "已存入資源庫", "Saved to Vault") + ": " + saved.FileName;
            }
        }
        catch (Exception e)
        {
            item.NoteIsError = true;
            item.StatusNote = e is InvalidOperationException
                ? Say("实例正在运行或写入，请稍后重试。", "實例正在執行或寫入，請稍後重試。", "Instance busy. Retry later.")
                : Say("请检查文件、占用或同名冲突。", "請檢查檔案、占用或同名衝突。", "Check the file, locks and name conflicts.");
            Trace.TraceWarning(e.Message);
        }
        finally { item.Busy = false; RenderList(); }
    }
}
