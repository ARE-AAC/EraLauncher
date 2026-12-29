namespace EraLauncher.Host;

internal sealed record TrayLabels(string Tip, string Title, string Hint, string Restore, string Exit)
{
    internal static TrayLabels For(string? language) => language?.Trim().ToLowerInvariant() switch
    {
        "en-us" or "en" => new("StarEra Launcher", "StarEra is running in the background",
            "Click the tray icon to restore the window. Right-click to quit.", "Show StarEra Launcher", "Quit"),
        "zh-tw" or "zh-hk" or "zh-hant" => new("浮星啟動器 · StarEra Launcher", "浮星啟動器 · 背景執行中",
            "按一下圖示即可還原視窗，按右鍵可完全結束。", "顯示浮星啟動器", "完全結束"),
        _ => new("浮星启动器 · StarEra Launcher", "浮星启动器 · 后台运行中",
            "点击托盘图标可随时恢复窗口，右键菜单可彻底退出。", "显示浮星启动器", "彻底退出")
    };
}
