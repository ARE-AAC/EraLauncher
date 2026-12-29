using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Config;
using EraLauncher.Core.Vault;
using Microsoft.Web.WebView2.Core;

namespace EraLauncher.Host;

internal sealed class InAppBrowserDownloads
{
    private readonly Border _panel;
    private readonly Border _header;
    private readonly TextBlock _title;
    private readonly Button _toggleBtn;
    private readonly Button _clearBtn;
    private readonly Button _closeBtn;
    private readonly StackPanel _list;
    private readonly EraServices _services;
    private readonly AppPaths _paths;
    private readonly List<BrowserDownloadEntry> _items;
    private bool _isDark = true;
    private string _lang;

    internal InAppBrowserDownloads(
        Border panel, Border header, TextBlock title,
        Button toggleBtn, Button clearBtn, Button closeBtn, StackPanel list,
        EraServices services, AppPaths paths)
    {
        _panel = panel;
        _header = header;
        _title = title;
        _toggleBtn = toggleBtn;
        _clearBtn = clearBtn;
        _closeBtn = closeBtn;
        _list = list;
        _services = services;
        _paths = paths;
        _lang = services.UiLanguage;
        _items = BrowserDownloadStore.Load(paths);

        _toggleBtn.Click += (_, _) => TogglePanel();
        _closeBtn.Click += (_, _) => _panel.Visibility = Visibility.Collapsed;
        _clearBtn.Click += (_, _) => ClearFinished();

        UpdateLabels();
        RenderList();
    }

    internal void Attach(CoreWebView2 core) => core.DownloadStarting += OnDownloadStarting;

    internal void SetLanguage(string lang)
    {
        _lang = lang;
        UpdateLabels();
        RenderList();
    }

    internal void ApplyTheme(bool isDark)
    {
        _isDark = isDark;
        var bg = isDark ? Color.FromRgb(18, 22, 34) : Color.FromRgb(244, 245, 251);
        var border = isDark ? Color.FromRgb(44, 52, 74) : Color.FromRgb(220, 224, 238);
        var fg = isDark ? Color.FromRgb(236, 240, 250) : Color.FromRgb(28, 32, 46);
        var btnBg = isDark ? Color.FromRgb(28, 34, 52) : Colors.White;

        _panel.Background = new SolidColorBrush(bg);
        _panel.BorderBrush = new SolidColorBrush(border);
        _header.BorderBrush = new SolidColorBrush(border);
        _title.Foreground = new SolidColorBrush(fg);
        foreach (var b in new[] { _clearBtn, _closeBtn })
        {
            b.Background = new SolidColorBrush(btnBg);
            b.Foreground = new SolidColorBrush(fg);
            b.BorderBrush = new SolidColorBrush(border);
        }
        RenderList();
    }

    private void TogglePanel()
    {
        _panel.Visibility = _panel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (_panel.Visibility == Visibility.Visible) RenderList();
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs args)
    {
        var op = args.DownloadOperation;
        var dest = BrowserDownloadStore.ResolveDestination(args.ResultFilePath);
        args.ResultFilePath = dest;
        args.Handled = true;

        var entry = new BrowserDownloadEntry
        {
            FileName = Path.GetFileName(dest),
            FilePath = dest,
            SourceUrl = op.Uri ?? "",
            ReceivedBytes = op.BytesReceived,
            TotalBytes = op.TotalBytesToReceive is > 0 ? (long)op.TotalBytesToReceive : null,
            State = "in_progress",
            Operation = op
        };
        _items.Insert(0, entry);
        if (_items.Count > 50) _items.RemoveRange(50, _items.Count - 50);

        op.BytesReceivedChanged += (_, _) =>
        {
            entry.ReceivedBytes = op.BytesReceived;
            if (op.TotalBytesToReceive is > 0) entry.TotalBytes = (long)op.TotalBytesToReceive;
            RenderList();
        };
        op.StateChanged += (_, _) =>
        {
            entry.ReceivedBytes = op.BytesReceived;
            if (op.TotalBytesToReceive is > 0) entry.TotalBytes = (long)op.TotalBytesToReceive;
            entry.State = op.State switch
            {
                CoreWebView2DownloadState.Completed => "completed",
                CoreWebView2DownloadState.Interrupted => op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? "cancelled" : "interrupted",
                _ => "in_progress"
            };
            if (entry.State != "in_progress")
            {
                entry.Operation = null;
                BrowserDownloadStore.Save(_paths, _items);
            }
            UpdateLabels();
            RenderList();
        };

        _panel.Visibility = Visibility.Visible;
        UpdateLabels();
        RenderList();
    }

    private void ClearFinished()
    {
        _items.RemoveAll(i => i.State != "in_progress");
        BrowserDownloadStore.Save(_paths, _items);
        UpdateLabels();
        RenderList();
    }

    private void UpdateLabels()
    {
        int active = _items.Count(i => i.State == "in_progress");
        bool en = _lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        bool tw = _lang.Equals("zh-TW", StringComparison.OrdinalIgnoreCase);
        var baseLbl = en ? "Downloads" : tw ? "下載" : "下载";
        _toggleBtn.Content = active > 0 ? $"{baseLbl} ({active})" : baseLbl;
        _title.Text = en ? "Browser Downloads" : tw ? "網頁下載管理" : "网页下载管理";
        _clearBtn.Content = en ? "Clear" : "清空";
    }

    private void RenderList()
    {
        _list.Children.Clear();
        bool en = _lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        bool tw = _lang.Equals("zh-TW", StringComparison.OrdinalIgnoreCase);
        var muted = new SolidColorBrush(_isDark ? Color.FromRgb(148, 163, 184) : Color.FromRgb(100, 116, 139));
        var fg = new SolidColorBrush(_isDark ? Color.FromRgb(236, 240, 250) : Color.FromRgb(28, 32, 46));
        var cardBg = new SolidColorBrush(_isDark ? Color.FromRgb(26, 31, 48) : Colors.White);
        var border = new SolidColorBrush(_isDark ? Color.FromRgb(46, 56, 82) : Color.FromRgb(220, 224, 238));
        var accent = new SolidColorBrush(Color.FromRgb(129, 140, 248));

        if (_items.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = en ? "No downloads yet.\nClick any download link in the page to manage it here, install to an instance, or save to your Resource Vault."
                    : tw ? "暫無下載記錄。\n在網頁點擊任意下載連結即可在此查看進度，並一鍵裝入實例或存入個人資源庫。"
                    : "暂无下载记录。\n在网页点击任意下载链接即可在此查看进度，并一键装入实例或存入个人资源库。",
                Foreground = muted,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 24, 6, 0),
                TextAlignment = TextAlignment.Center
            });
            return;
        }

        foreach (var item in _items)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = item.FileName,
                Foreground = fg,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = item.FilePath
            });

            var statusText = item.State switch
            {
                "in_progress" => BrowserDownloadStore.FormatProgress(item.ReceivedBytes, item.TotalBytes, en, tw),
                "completed" => $"{(en ? "Completed" : "已完成")} · {BrowserDownloadStore.FormatBytes(item.ReceivedBytes > 0 ? item.ReceivedBytes : BrowserDownloadStore.SafeFileSize(item.FilePath))}",
                "cancelled" => en ? "Cancelled" : "已取消",
                _ => en ? "Failed" : tw ? "下載失敗" : "下载失败"
            };
            stack.Children.Add(new TextBlock
            {
                Text = statusText,
                Foreground = item.State == "completed" ? new SolidColorBrush(Color.FromRgb(52, 211, 153)) : muted,
                FontSize = 11,
                Margin = new Thickness(0, 3, 0, 0)
            });

            if (item.State == "in_progress")
            {
                stack.Children.Add(new ProgressBar
                {
                    Height = 4,
                    Margin = new Thickness(0, 6, 0, 4),
                    Minimum = 0,
                    Maximum = 100,
                    Foreground = accent,
                    Background = border,
                    BorderThickness = new Thickness(0),
                    IsIndeterminate = item.TotalBytes is null or <= 0,
                    Value = item.TotalBytes is > 0 ? Math.Clamp(item.ReceivedBytes * 100.0 / item.TotalBytes.Value, 0, 100) : 0
                });
            }

            var actions = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
            if (item.State == "in_progress")
            {
                actions.Children.Add(MakeSmallBtn(en ? "Cancel" : "取消", () => item.Operation?.Cancel()));
            }
            else if (item.State == "completed" && File.Exists(item.FilePath))
            {
                if (ResourceVaultClassifier.IsSupportedArchive(item.FilePath))
                {
                    actions.Children.Add(MakeSmallBtn(en ? "Install" : tw ? "裝入實例" : "装入实例", () => _ = QuickInstallAsync(item), primary: true));
                    actions.Children.Add(MakeSmallBtn(en ? "Save to Vault" : tw ? "存入資源庫" : "存入资源库", () => QuickSaveToVault(item, en, tw)));
                }
                actions.Children.Add(MakeSmallBtn(en ? "Folder" : tw ? "目錄" : "目录", () => BrowserDownloadStore.OpenInExplorer(item.FilePath)));
                actions.Children.Add(MakeSmallBtn(en ? "Open" : tw ? "開啟" : "打开", () => BrowserDownloadStore.OpenFile(item.FilePath)));
            }
            stack.Children.Add(actions);

            if (!string.IsNullOrWhiteSpace(item.StatusNote))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = item.StatusNote,
                    Foreground = item.NoteIsError ? new SolidColorBrush(Color.FromRgb(248, 113, 113)) : accent,
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 5, 0, 0)
                });
            }

            _list.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8),
                Child = stack
            });
        }
    }

    private Button MakeSmallBtn(string label, Action onClick, bool primary = false)
    {
        var btn = new Button
        {
            Content = label,
            Height = 24,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(0, 0, 5, 4),
            FontSize = 11,
            Cursor = System.Windows.Input.Cursors.Hand,
            BorderThickness = new Thickness(1),
            Background = primary ? new SolidColorBrush(Color.FromRgb(99, 102, 241))
                : new SolidColorBrush(_isDark ? Color.FromRgb(34, 41, 64) : Color.FromRgb(241, 243, 249)),
            Foreground = primary ? Brushes.White
                : new SolidColorBrush(_isDark ? Color.FromRgb(226, 232, 240) : Color.FromRgb(30, 41, 59)),
            BorderBrush = primary ? new SolidColorBrush(Color.FromRgb(129, 140, 248))
                : new SolidColorBrush(_isDark ? Color.FromRgb(56, 68, 98) : Color.FromRgb(203, 213, 225))
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private async Task QuickInstallAsync(BrowserDownloadEntry item)
    {
        item.NoteIsError = false;
        item.StatusNote = _lang.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "Installing to active instance…" : "正在装入当前实例...";
        RenderList();
        try
        {
            var outcome = await Task.Run(() => _services.InstallDownloadToActiveInstanceAsync(item.FilePath));
            item.NoteIsError = !outcome.Ok;
            item.StatusNote = (outcome.Ok ? "✓ " : "! ") + outcome.Message;
        }
        catch (Exception ex)
        {
            item.NoteIsError = true;
            item.StatusNote = "! " + ex.Message;
        }
        RenderList();
    }

    private void QuickSaveToVault(BrowserDownloadEntry item, bool en, bool tw)
    {
        try
        {
            var saved = _services.SaveDownloadToVault(item.FilePath, item.SourceUrl);
            var kindText = BrowserDownloadStore.KindDisplayName(saved.Kind, en, tw);
            item.NoteIsError = false;
            item.StatusNote = en ? $"✓ Saved to Vault ({kindText})"
                : tw ? $"✓ 已存入個人資源庫（{kindText}）"
                : $"✓ 已存入个人资源库（{kindText}）";
        }
        catch (Exception ex)
        {
            item.NoteIsError = true;
            item.StatusNote = "! " + ex.Message;
        }
        RenderList();
    }
}
