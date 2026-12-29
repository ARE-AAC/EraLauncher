using System.Text.RegularExpressions;

namespace EraLauncher.Core.Localization;

internal static class WebTranslationGlossary
{
    private static readonly Dictionary<string, (string ZhCn, string ZhTw)> ExactTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Mods"] = ("模组", "模組"),
        ["Mod"] = ("模组", "模組"),
        ["Modpacks"] = ("整合包", "整合包"),
        ["Modpack"] = ("整合包", "整合包"),
        ["Shaders"] = ("光影", "光影"),
        ["Shader"] = ("光影", "光影"),
        ["Resource Packs"] = ("资源包", "資源包"),
        ["Data Packs"] = ("数据包", "資料包"),
        ["Plugins"] = ("插件", "外掛"),
        ["Worlds"] = ("地图存档", "地圖存檔"),
        ["Description"] = ("简介", "簡介"),
        ["Overview"] = ("概览", "概覽"),
        ["Files"] = ("文件", "檔案"),
        ["Gallery"] = ("图库", "圖庫"),
        ["Relations"] = ("依赖关系", "相依關係"),
        ["Dependencies"] = ("前置依赖", "前置相依"),
        ["Issues"] = ("问题反馈", "問題回報"),
        ["Source"] = ("源码", "原始碼"),
        ["Wiki"] = ("百科文档", "百科文件"),
        ["Changelog"] = ("更新日志", "更新日誌"),
        ["Versions"] = ("版本", "版本"),
        ["Version"] = ("版本", "版本"),
        ["Featured versions"] = ("推荐版本", "推薦版本"),
        ["All versions"] = ("全部版本", "全部版本"),
        ["Download"] = ("下载", "下載"),
        ["Downloads"] = ("下载量", "下載量"),
        ["Followers"] = ("关注者", "關注者"),
        ["Follow"] = ("关注", "關注"),
        ["Save"] = ("收藏", "收藏"),
        ["Report"] = ("举报", "檢舉"),
        ["Details"] = ("详情", "詳情"),
        ["Creators"] = ("创作者", "創作者"),
        ["Creator"] = ("创作者", "創作者"),
        ["Members"] = ("成员", "成員"),
        ["Member"] = ("成员", "成員"),
        ["Owner"] = ("所有者", "擁有者"),
        ["Author"] = ("作者", "作者"),
        ["Authors"] = ("作者", "作者"),
        ["Contributors"] = ("贡献者", "貢獻者"),
        ["Created"] = ("创建时间", "建立時間"),
        ["Published"] = ("发布时间", "發佈時間"),
        ["Updated"] = ("更新时间", "更新時間"),
        ["License"] = ("开源协议", "開源協議"),
        ["Licensed"] = ("开源协议", "開源協議"),
        ["Open source"] = ("开源", "開源"),
        ["All Rights Reserved"] = ("保留所有权利", "保留所有權利"),
        ["Browse"] = ("浏览", "瀏覽"),
        ["Browse All"] = ("浏览全部", "瀏覽全部"),
        ["Discover"] = ("发现", "探索"),
        ["Create"] = ("创作", "創作"),
        ["Search"] = ("搜索", "搜尋"),
        ["Sign In"] = ("登录", "登入"),
        ["Sign Up"] = ("注册", "註冊"),
        ["Go Premium"] = ("升级会员", "升級會員"),
        ["Get CurseForge App"] = ("获取 CurseForge 客户端", "取得 CurseForge 用戶端"),
        ["Platforms"] = ("平台", "平台"),
        ["Loaders"] = ("加载器", "載入器"),
        ["Game Versions"] = ("游戏版本", "遊戲版本"),
        ["Categories"] = ("分类", "分類"),
        ["Compatibility"] = ("兼容性", "相容性"),
        ["Supported environments"] = ("支持的环境", "支援的環境"),
        ["External resources"] = ("外部链接", "外部連結"),
        ["Technical information"] = ("技术信息", "技術資訊"),
        ["Project ID"] = ("项目 ID", "專案 ID"),
        ["Client"] = ("客户端", "用戶端"),
        ["Server"] = ("服务端", "伺服器"),
        ["Client side"] = ("客户端", "用戶端"),
        ["Server side"] = ("服务端", "伺服器"),
        ["Client and server"] = ("客户端与服务端", "用戶端與伺服器"),
        ["Client or server"] = ("客户端或服务端", "用戶端或伺服器"),
        ["Required"] = ("必需", "必需"),
        ["Optional"] = ("可选", "可選"),
        ["Unsupported"] = ("不支持", "不支援"),
        ["Latest release"] = ("最新版本", "最新版本"),
        ["Releases"] = ("发行版", "發行版"),
        ["Read more"] = ("展开更多", "展開更多"),
        ["Show more"] = ("显示更多", "顯示更多"),
        ["Show less"] = ("收起", "收合"),
        ["Minecraft"] = ("我的世界", "當個創世神"),
        ["Minecraft: Java Edition"] = ("我的世界：Java 版", "當個創世神：Java 版")
    };

    private static readonly HashSet<string> PreservedTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Fabric", "Forge", "NeoForge", "Quilt", "OptiFine", "Iris", "Sodium",
        "Modrinth", "CurseForge", "GitHub", "GitLab", "Discord",
        "MIT", "GPL", "LGPL", "AGPL", "BSD", "Apache", "ISC", "MPL", "CC0", "Zlib", "Unlicense"
    };

    private static readonly Regex BareLicensePattern = new(
        @"^(?<lic>(?:MIT|BSD|Apache|GPL|LGPL|AGPL|MPL|ISC|CC0|Zlib|Unlicense)(?:[- ]?(?:v?\d+(?:\.\d+)*|Clause|only|or-later))*)(?<suffix>\s+License)?$",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    private static readonly Regex FileNamePattern = new(
        @"^[A-Za-z0-9][A-Za-z0-9_.+-]+\.(?:jar|zip|mrpack|json|toml|ya?ml|ini|cfg|conf|properties|exe|msi|dll|sh|bat|ps1|gz|png|jpe?g|webp|svg|md|txt|log)$",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    private static readonly Regex LicensedPattern = new(
        @"^(?:Licensed|License)\s+(?<lic>[A-Za-z0-9._+\-/\s()]{2,48})$",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    private static readonly Regex MetaTimePattern = new(
        @"^(?<verb>Published|Updated|Created)\s+(?:(?<num>\d+|a|an)\s+(?<unit>second|minute|hour|day|week|month|year)s?\s+ago|(?<special>just now|yesterday|today))$",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    private static readonly Regex RelativeTimePattern = new(
        @"^(?<num>\d+|a|an)\s+(?<unit>second|minute|hour|day|week|month|year)s?\s+ago$",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    private static readonly Regex ZeroWidthChars = new(@"[\u200B\uFEFF]", RegexOptions.NonBacktracking);

    internal static bool TryTranslate(string text, string target, out string translated)
    {
        if (target is not ("zh-CN" or "zh-TW"))
        {
            translated = "";
            return false;
        }
        bool tw = target == "zh-TW";
        if (PreservedTerms.Contains(text) || (text.Length <= 140 && FileNamePattern.IsMatch(text)))
        {
            translated = text;
            return true;
        }
        var bareLic = BareLicensePattern.Match(text);
        if (bareLic.Success)
        {
            var licName = bareLic.Groups["lic"].Value.Trim();
            translated = bareLic.Groups["suffix"].Success
                ? licName + (tw ? " 授權協議" : " 开源协议")
                : licName;
            return true;
        }
        if (ExactTerms.TryGetValue(text, out var entry))
        {
            translated = tw ? entry.ZhTw : entry.ZhCn;
            return true;
        }
        var lic = LicensedPattern.Match(text);
        if (lic.Success && Regex.IsMatch(lic.Groups["lic"].Value,
            @"^(?:All Rights Reserved|MIT|BSD|Apache|GPL|LGPL|AGPL|MPL|CC|ISC|Unlicense|Zlib)(?:$|[- .0-9])",
            RegexOptions.IgnoreCase | RegexOptions.NonBacktracking))
        {
            var rawLic = lic.Groups["lic"].Value.Trim();
            var licText = rawLic.Equals("All Rights Reserved", StringComparison.OrdinalIgnoreCase)
                ? (tw ? "保留所有權利" : "保留所有权利")
                : rawLic;
            translated = (tw ? "授權協議：" : "开源协议：") + licText;
            return true;
        }
        var mt = MetaTimePattern.Match(text);
        if (mt.Success)
        {
            var verb = mt.Groups["verb"].Value.ToLowerInvariant() switch
            {
                "published" => tw ? "發佈於" : "发布于",
                "updated" => tw ? "更新於" : "更新于",
                _ => tw ? "建立於" : "创建于"
            };
            var special = mt.Groups["special"].Value.ToLowerInvariant();
            if (!string.IsNullOrEmpty(special))
            {
                var rel = special switch
                {
                    "just now" => tw ? "剛剛" : "刚刚",
                    "yesterday" => "昨天",
                    _ => "今天"
                };
                translated = $"{verb} {rel}";
                return true;
            }
            translated = $"{verb} {FormatAgo(mt.Groups["num"].Value, mt.Groups["unit"].Value, tw)}";
            return true;
        }
        var rt = RelativeTimePattern.Match(text);
        if (rt.Success)
        {
            translated = FormatAgo(rt.Groups["num"].Value, rt.Groups["unit"].Value, tw);
            return true;
        }
        translated = "";
        return false;
    }

    internal static string CleanOutput(string text, string target, string source)
    {
        var cleaned = ZeroWidthChars.Replace(text, "").Trim();
        if (target is not ("zh-CN" or "zh-TW") || cleaned.Length == 0) return cleaned;
        if (source.Contains("Modrinth", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned.Replace("莫德林", "Modrinth", StringComparison.Ordinal);
        if (source.Contains("CurseForge", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned.Replace("诅咒锻造", "CurseForge", StringComparison.Ordinal)
                .Replace("詛咒鍛造", "CurseForge", StringComparison.Ordinal);
        if (target == "zh-CN" && Regex.IsMatch(source, @"\binventory\s+slots?\b", RegexOptions.IgnoreCase))
            cleaned = cleaned.Replace("原始库存位置", "原有物品栏槽位", StringComparison.Ordinal)
                .Replace("原来的库存位置", "原有的物品栏槽位", StringComparison.Ordinal)
                .Replace("库存位置", "物品栏槽位", StringComparison.Ordinal)
                .Replace("库存槽", "物品栏槽位", StringComparison.Ordinal);
        return cleaned;
    }

    private static string FormatAgo(string rawNum, string rawUnit, bool tw)
    {
        var num = rawNum.Equals("a", StringComparison.OrdinalIgnoreCase) || rawNum.Equals("an", StringComparison.OrdinalIgnoreCase)
            ? "1"
            : rawNum;
        var unit = rawUnit.ToLowerInvariant() switch
        {
            "second" => "秒",
            "minute" => tw ? "分鐘" : "分钟",
            "hour" => tw ? "小時" : "小时",
            "day" => "天",
            "week" => tw ? "週" : "周",
            "month" => tw ? "個月" : "个月",
            _ => "年"
        };
        return $"{num} {unit}前";
    }
}
