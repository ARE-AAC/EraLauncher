using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Discover;

public sealed record ExternalResourceLink(string Label, string Platform, string Url);

public sealed record MinecraftVersionEntry(string Id, string Type, DateTimeOffset ReleaseTimeUtc, bool IsAprilFools);

public sealed record MinecraftVersionManifestResponse(
    string LatestRelease,
    string LatestSnapshot,
    List<MinecraftVersionEntry> Releases,
    List<MinecraftVersionEntry> Snapshots,
    List<MinecraftVersionEntry> OldVersions,
    List<MinecraftVersionEntry> AprilFools);

public sealed record DiscoverSearchQuery
{
    public string Channel { get; init; } = "mod"; // mod | modpack | datapack | resourcepack | shader | skin
    public string? Query { get; init; }
    public string? McVersion { get; init; }
    public string? Loader { get; init; } // neoforge | forge | fabric | quilt | iris | optifine
    public string? Category { get; init; } // Modrinth category slug
    public string? Source { get; init; } // all | modrinth
    public string Sort { get; init; } = "downloads"; // relevance | downloads | newest | updated
    public int Limit { get; init; } = 24;
    public int Offset { get; init; } = 0;
}

public sealed record DiscoverItem
{
    public required string ProjectId { get; init; }
    public required string Slug { get; init; }
    public required string Title { get; init; }
    public string? ChineseTitle { get; init; }
    public required string Description { get; init; }
    public required string Channel { get; init; }
    public string Author { get; init; } = "";
    public string SourceName { get; init; } = "Modrinth";
    public string? IconUrl { get; init; }
    public string? CoverUrl { get; init; }
    public long Downloads { get; init; }
    public DateTimeOffset? DateModified { get; init; }
    public string VersionRange { get; init; } = "";
    public List<string> Loaders { get; init; } = new();
    public List<string> Categories { get; init; } = new();
    public List<string> ChineseCategories { get; init; } = new();
    public List<string> Versions { get; init; } = new();
    public List<ExternalResourceLink> ExternalLinks { get; init; } = new();
}

public sealed record DiscoverSearchResponse(int TotalHits, List<DiscoverItem> Items);

public sealed record ModrinthVersionDownload(
    string VersionId,
    string VersionNumber,
    string FileName,
    string DownloadUrl,
    string? Sha1,
    List<string> RequiredDependencyProjectIds);

public sealed record ResourceInstallResult
{
    public bool IsSuccess { get; init; }
    public required string PrimaryFileName { get; init; }
    public required string TargetDirectory { get; init; }
    public bool HasChineseLang { get; init; } = true;
    public List<string> InstalledDependencies { get; init; } = new();
    public List<string> SkippedExistingDependencies { get; init; } = new();
    public string? Message { get; init; }
}

public sealed class DiscoverService
{
    private static readonly string[] MojangManifestUrls =
    {
        "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json",
        "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json"
    };

    private static readonly HashSet<string> KnownAprilFoolsIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "2.0", "15w14a", "1.RV-Pre1", "3D Shareware v1.34", "20w14infinite",
        "22w13oneblockatatime", "23w13a_or_b", "24w14potato", "25w14craftmine"
    };

    // High-frequency Chinese <-> English Modrinth slug/title dictionary (supports Chinese search + bilingual card display)
    private static readonly Dictionary<string, string> SlugToChinese = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sodium"] = "钠",
        ["iris"] = "Iris 光影加载器",
        ["lithium"] = "锂",
        ["ferrite-core"] = "铁氧体磁芯",
        ["entityculling"] = "实体渲染机制优化",
        ["immediatelyfast"] = "极速渲染优化",
        ["modernfix"] = "现代修复",
        ["cloth-config"] = "Cloth Config 配置库",
        ["yacl"] = "YACL 配置库",
        ["fabric-api"] = "Fabric API 前置库",
        ["modmenu"] = "模组菜单",
        ["jei"] = "JEI 物品管理器",
        ["rei"] = "REI 物品管理器",
        ["emi"] = "EMI 物品管理器",
        ["jade"] = "玉 (信息显示)",
        ["wthit"] = "WTHIT 信息显示",
        ["appleskin"] = "苹果皮 (饱食度显示)",
        ["xaeros-minimap"] = "Xaero 的小地图",
        ["xaeros-world-map"] = "Xaero 的世界地图",
        ["journeymap"] = "旅行地图",
        ["create"] = "机械动力",
        ["farmers-delight"] = "农夫乐事",
        ["farmers-delight-refabricated"] = "农夫乐事 (Fabric)",
        ["sophisticated-backpacks"] = "精妙背包",
        ["sophisticated-storage"] = "精妙存储",
        ["waystones"] = "传送石碑",
        ["biomes-o-plenty"] = "超多生物群系",
        ["terralith"] = "Terralith 地形大修",
        ["tectonic"] = "板块构造地形",
        ["distant-horizons"] = "遥远的地平线 (LOD 远景)",
        ["carry-on"] = "搬运 (抱起方块与生物)",
        ["sound-physics-remastered"] = "物理声效重制版",
        ["ambient-sounds"] = "环境音效",
        ["presence-footsteps"] = "真实脚步声",
        ["controlify"] = "Controlify 手柄原生支持",
        ["patchouli"] = "帕秋莉手册",
        ["ftb-quests"] = "FTB 任务",
        ["supplementaries"] = "锦致装饰",
        ["architectury-api"] = "Architectury 前置库",
        ["geckolib"] = "GeckoLib 动画前置",
        ["curios"] = "饰品栏 (Curios)",
        ["trinkets"] = "饰品栏 (Trinkets)",
        ["placebo"] = "Placebo 前置库",
        ["moonlight"] = "Moonlight 前置库",
        ["balm"] = "Balm 前置库",
        ["bookshelf"] = "Bookshelf 书架前置",
        ["collective"] = "Collective 前置库",
        ["puzzles-lib"] = "Puzzles Lib 前置库",
        ["kotlin-for-forge"] = "Kotlin for Forge",
        ["fabric-language-kotlin"] = "Fabric Kotlin 语言库",
        ["complementary-reimagined"] = "互补光影 · 重构版",
        ["complementary-unbound"] = "互补光影 · 解放版",
        ["bsl-shaders"] = "BSL 光影",
        ["bliss-shader"] = "Bliss 写实光影",
        ["solas-shader"] = "Solas 奇幻光影",
        ["photon-shader"] = "Photon 写实大气光影",
        ["makeup-ultra-fast-shaders"] = "MakeUp 极速光影",
        ["sildurs-vibrant-shaders"] = "Sildur 鲜艳光影",
        ["rethinking-voxels"] = "重思体素光追光影",
        ["fresh-animations"] = "鲜活动画资源包",
        ["better-leaves"] = "更茂密的树叶",
        ["stay-true"] = "回归本真材质包",
        ["bare-bones"] = "宣传片极简材质",
        ["fabulously-optimized"] = "极致性能优化整合包",
        ["cobblemon-modpack"] = "方糖宝可梦官方整合包",
        ["simply-optimized"] = "纯粹性能优化整合包",
        ["additive"] = "Additive 轻量优化包"
    };

    private static readonly Dictionary<string, string> CategoryToChinese = new(StringComparer.OrdinalIgnoreCase)
    {
        ["worldgen"] = "世界生成",
        ["technology"] = "科技",
        ["food"] = "食物与烹饪",
        ["game-mechanics"] = "游戏机制",
        ["transportation"] = "运输",
        ["storage"] = "仓储",
        ["magic"] = "魔法",
        ["adventure"] = "冒险",
        ["decoration"] = "装饰",
        ["mobs"] = "生物",
        ["utility"] = "实用",
        ["equipment"] = "装备与工具",
        ["optimization"] = "性能优化",
        ["library"] = "支持库",
        ["social"] = "社交",
        ["economy"] = "经济",
        ["management"] = "服务器管理",
        ["cursed"] = "鬼畜",
        ["combat"] = "战斗",
        ["quests"] = "任务",
        ["challenging"] = "硬核",
        ["kitchen-sink"] = "水槽包",
        ["lightweight"] = "轻量",
        ["multiplayer"] = "多人",
        ["vanilla-like"] = "原版风",
        ["realistic"] = "写实风",
        ["semi-realistic"] = "半写实",
        ["fantasy"] = "幻想风",
        ["cartoon"] = "卡通风",
        ["simplistic"] = "简洁",
        ["themed"] = "主题化",
        ["tweaks"] = "改良",
        ["entities"] = "含实体",
        ["audio"] = "含声音",
        ["fonts"] = "含字体",
        ["models"] = "含模型",
        ["locale"] = "含语言",
        ["gui"] = "含 UI",
        ["core-shaders"] = "核心着色器",
        ["modded"] = "兼容 Mod",
        ["colored-lighting"] = "彩色光照",
        ["path-tracing"] = "路径追踪",
        ["pbr"] = "PBR",
        ["reflections"] = "反射",
        ["potato"] = "极低负荷",
        ["low"] = "低负荷",
        ["medium"] = "中负荷",
        ["high"] = "高负荷",
        ["8x-"] = "8x",
        ["16x"] = "16x",
        ["32x"] = "32x",
        ["48x"] = "48x",
        ["64x"] = "64x",
        ["128x"] = "128x",
        ["256x"] = "256x",
        ["512x+"] = "512x+"
    };

    private static readonly HashSet<string> VisibleLoaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "neoforge", "forge", "fabric", "quilt", "iris", "optifine", "datapack"
    };

    private static readonly HashSet<string> LoaderCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "neoforge", "forge", "fabric", "quilt", "iris", "optifine", "vanilla", "datapack",
        "babric", "bta-babric", "liteloader", "modloader", "ornithe", "rift", "legacy-fabric",
        "canvas", "minecraft", "sponge", "bukkit", "spigot", "paper", "purpur", "folia", "velocity", "bungeecord", "waterfall"
    };

    private readonly HttpClient _http;
    private MinecraftVersionManifestResponse? _cachedManifest;
    private DateTimeOffset _manifestFetchedUtc;

    public DiscoverService(HttpClient http)
    {
        _http = http;
    }

    public async Task<MinecraftVersionManifestResponse> GetMinecraftVersionManifestAsync(bool forceRefresh = false, bool preferOfficial = false, CancellationToken ct = default)
    {
        if (!forceRefresh && _cachedManifest is not null && DateTimeOffset.UtcNow - _manifestFetchedUtc < TimeSpan.FromMinutes(30))
            return _cachedManifest;

        var urls = preferOfficial ? MojangManifestUrls.Reverse().ToArray() : MojangManifestUrls;
        Exception? lastErr = null;
        foreach (var url in urls)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0");
                using var resp = await _http.SendAsync(req, cts.Token);
                resp.EnsureSuccessStatusCode();

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                var root = doc.RootElement;
                var latestRel = root.GetProperty("latest").GetProperty("release").GetString() ?? "1.21.1";
                var latestSnap = root.GetProperty("latest").GetProperty("snapshot").GetString() ?? latestRel;

                var releases = new List<MinecraftVersionEntry>();
                var snapshots = new List<MinecraftVersionEntry>();
                var olds = new List<MinecraftVersionEntry>();
                var aprilFools = new List<MinecraftVersionEntry>();

                foreach (var v in root.GetProperty("versions").EnumerateArray())
                {
                    var id = v.GetProperty("id").GetString() ?? "";
                    var type = v.GetProperty("type").GetString() ?? "release";
                    var timeStr = v.TryGetProperty("releaseTime", out var rt) ? rt.GetString() : null;
                    DateTimeOffset.TryParse(timeStr, out var dt);
                    var isApril = KnownAprilFoolsIds.Contains(id) || (dt.Month == 4 && dt.Day == 1 && type == "snapshot");

                    var entry = new MinecraftVersionEntry(id, type, dt, isApril);
                    if (isApril) aprilFools.Add(entry);
                    else if (type == "release") releases.Add(entry);
                    else if (type == "snapshot") snapshots.Add(entry);
                    else olds.Add(entry);
                }

                _cachedManifest = new MinecraftVersionManifestResponse(latestRel, latestSnap, releases, snapshots, olds, aprilFools);
                _manifestFetchedUtc = DateTimeOffset.UtcNow;
                return _cachedManifest;
            }
            catch (Exception ex)
            {
                lastErr = ex;
            }
        }

        throw new InvalidOperationException($"无法获取 Minecraft 官方版本列表：{lastErr?.Message}");
    }

    public async Task<DiscoverSearchResponse> SearchModrinthAsync(DiscoverSearchQuery query, CancellationToken ct = default)
    {
        var projectType = query.Channel.ToLowerInvariant() switch
        {
            "modpack" => "modpack",
            "shader" => "shader",
            "resourcepack" => "resourcepack",
            "datapack" or "world" => "datapack",
            _ => "mod"
        };

        var facets = new List<string> { $"[\"project_type:{projectType}\"]" };
        if (!string.IsNullOrWhiteSpace(query.McVersion))
            facets.Add($"[\"versions:{query.McVersion.Trim()}\"]");
        if (!string.IsNullOrWhiteSpace(query.Loader) && !query.Loader.Equals("all", StringComparison.OrdinalIgnoreCase))
            facets.Add($"[\"categories:{query.Loader.Trim().ToLowerInvariant()}\"]");
        if (!string.IsNullOrWhiteSpace(query.Category) && !query.Category.Equals("all", StringComparison.OrdinalIgnoreCase))
            facets.Add($"[\"categories:{query.Category.Trim().ToLowerInvariant()}\"]");

        var facetsParam = "[" + string.Join(",", facets) + "]";
        var index = query.Sort is "downloads" or "newest" or "updated" ? query.Sort : "relevance";

        // Translate common Chinese keywords into English slug/term so searching "钠" or "机械动力" hits instantly
        var effectiveQuery = TranslateChineseQueryIfMatched(query.Query);
        var q = Uri.EscapeDataString(effectiveQuery);
        var url = $"https://api.modrinth.com/v2/search?query={q}&facets={Uri.EscapeDataString(facetsParam)}&index={index}&limit={Math.Clamp(query.Limit, 1, 40)}&offset={Math.Max(0, query.Offset)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0 (https://github.com/era-launcher)");

        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var total = doc.RootElement.TryGetProperty("total_hits", out var th) ? th.GetInt32() : 0;
        var list = new List<DiscoverItem>();

        if (doc.RootElement.TryGetProperty("hits", out var hits) && hits.ValueKind == JsonValueKind.Array)
        {
            foreach (var h in hits.EnumerateArray())
            {
                var pid = h.GetProperty("project_id").GetString() ?? "";
                var slug = h.GetProperty("slug").GetString() ?? pid;
                var title = h.GetProperty("title").GetString() ?? slug;
                var desc = h.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
                var author = h.TryGetProperty("author", out var a) ? a.GetString() ?? "" : "";
                var icon = h.TryGetProperty("icon_url", out var ic) ? ic.GetString() : null;
                var cover = h.TryGetProperty("featured_gallery", out var fg) && fg.ValueKind == JsonValueKind.String ? fg.GetString() : null;
                var downloads = h.TryGetProperty("downloads", out var dl) ? dl.GetInt64() : 0;

                DateTimeOffset? modified = null;
                if (h.TryGetProperty("date_modified", out var dm) && dm.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(dm.GetString(), out var parsedMod))
                    modified = parsedMod;

                var allCats = h.TryGetProperty("categories", out var ca) && ca.ValueKind == JsonValueKind.Array
                    ? ca.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
                    : new List<string>();

                var loaders = allCats.Where(c => VisibleLoaders.Contains(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var featureCats = allCats.Where(c => !LoaderCategories.Contains(c)).Take(5).ToList();
                var zhCats = featureCats
                    .Select(c => CategoryToChinese.TryGetValue(c, out var zh) ? zh : c)
                    .Distinct()
                    .ToList();

                var vers = h.TryGetProperty("versions", out var ve) && ve.ValueKind == JsonValueKind.Array
                    ? ve.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
                    : new List<string>();

                var versionRange = FormatVersionRange(vers);
                SlugToChinese.TryGetValue(slug, out var zhTitle);

                list.Add(new DiscoverItem
                {
                    ProjectId = pid,
                    Slug = slug,
                    Title = title,
                    ChineseTitle = zhTitle,
                    Description = desc,
                    Channel = query.Channel,
                    Author = author,
                    SourceName = "Modrinth",
                    IconUrl = icon,
                    CoverUrl = cover,
                    Downloads = downloads,
                    DateModified = modified,
                    VersionRange = versionRange,
                    Loaders = loaders,
                    Categories = featureCats,
                    ChineseCategories = zhCats,
                    Versions = vers.TakeLast(6).ToList(),
                    ExternalLinks = BuildExternalLinks(projectType, slug, title)
                });
            }
        }

        return new DiscoverSearchResponse(total, list);
    }

    public async Task<IReadOnlyList<ExternalResourceLink>> GetProjectFullLinksAsync(string projectId, string slug, string title, string channel, CancellationToken ct = default)
    {
        var projectType = channel.ToLowerInvariant() switch
        {
            "modpack" => "modpack",
            "shader" => "shader",
            "resourcepack" => "resourcepack",
            "datapack" or "world" => "datapack",
            _ => "mod"
        };
        var links = BuildExternalLinks(projectType, slug, title);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}");
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0");
            using var resp = await _http.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                var r = doc.RootElement;
                TryAppendLink(links, "GitHub / 源码", "github", r, "source_url");
                TryAppendLink(links, "官方 Wiki", "wiki", r, "wiki_url");
                TryAppendLink(links, "问题反馈", "issues", r, "issues_url");
                TryAppendLink(links, "社区 Discord", "discord", r, "discord_url");
            }
        }
        catch { }

        return links;
    }

    public async Task<ModrinthVersionDownload?> ResolveLatestDownloadAsync(string projectId, string? mcVersion, string? loader, CancellationToken ct = default)
    {
        var url = $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}/version";
        var qs = new List<string>();
        if (!string.IsNullOrWhiteSpace(mcVersion))
            qs.Add("game_versions=" + Uri.EscapeDataString($"[\"{mcVersion.Trim()}\"]"));
        if (!string.IsNullOrWhiteSpace(loader) && !loader.Equals("all", StringComparison.OrdinalIgnoreCase) && !loader.Equals("vanilla", StringComparison.OrdinalIgnoreCase))
            qs.Add("loaders=" + Uri.EscapeDataString($"[\"{loader.Trim().ToLowerInvariant()}\"]"));
        if (qs.Count > 0) url += "?" + string.Join("&", qs);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0");
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return null;

        var first = doc.RootElement[0];
        var verId = first.GetProperty("id").GetString() ?? "";
        var verNum = first.GetProperty("version_number").GetString() ?? "";
        var files = first.GetProperty("files");
        if (files.GetArrayLength() == 0) return null;

        JsonElement chosenFile = files[0];
        foreach (var f in files.EnumerateArray())
        {
            if (f.TryGetProperty("primary", out var pr) && pr.ValueKind == JsonValueKind.True)
            {
                chosenFile = f;
                break;
            }
        }

        var fileName = chosenFile.GetProperty("filename").GetString() ?? $"{projectId}.jar";
        var dlUrl = chosenFile.GetProperty("url").GetString() ?? "";
        string? sha1 = chosenFile.TryGetProperty("hashes", out var h) && h.TryGetProperty("sha1", out var s1) ? s1.GetString() : null;

        var requiredDeps = new List<string>();
        if (first.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in deps.EnumerateArray())
            {
                var depType = d.TryGetProperty("dependency_type", out var dt) ? dt.GetString() : null;
                var depPid = d.TryGetProperty("project_id", out var dp) ? dp.GetString() : null;
                if (string.Equals(depType, "required", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(depPid))
                {
                    requiredDeps.Add(depPid);
                }
            }
        }

        return new ModrinthVersionDownload(verId, verNum, fileName, dlUrl, sha1, requiredDeps);
    }

    /// <summary>
    /// Downloads a Mod / Shader / ResourcePack / Datapack directly into the target instance,
    /// recursively installing missing required Mod dependencies while skipping already-installed ones.
    /// </summary>
    public async Task<ResourceInstallResult> DownloadResourceToInstanceAsync(
        string projectId,
        string channel,
        EraInstance instance,
        HttpClient downloadHttp,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        var ch = channel.ToLowerInvariant();
        var targetSubDir = ch switch
        {
            "shader" => "shaderpacks",
            "resourcepack" => "resourcepacks",
            "datapack" or "world" => Directory.Exists(Path.Combine(instance.GameDir, "moonlight-global-datapacks"))
                ? "moonlight-global-datapacks"
                : "datapacks",
            _ => "mods"
        };

        var targetDir = Path.Combine(instance.GameDir, targetSubDir);
        Directory.CreateDirectory(targetDir);

        var loaderFilter = ch == "mod" && instance.LoaderType != ModLoaderType.Vanilla
            ? instance.LoaderType.ToString().ToLowerInvariant()
            : null;

        progress?.Report(new TransferProgress("解析兼容版本与前置依赖", 10));
        var primaryDl = await ResolveLatestDownloadAsync(projectId, instance.McVersion, loaderFilter, ct)
            ?? await ResolveLatestDownloadAsync(projectId, instance.McVersion, null, ct)
            ?? throw new InvalidOperationException($"未找到适配 MC {instance.McVersion} ({instance.LoaderType}) 的兼容版本。");

        // Index existing files in targetDir by SHA-1 and filename so installed dependencies are skipped
        var existingHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(targetDir))
        {
            existingNames.Add(Path.GetFileName(f));
            try
            {
                await using var fs = File.OpenRead(f);
                var h = Convert.ToHexString(await SHA1.HashDataAsync(fs, ct));
                existingHashes.Add(h);
            }
            catch { }
        }

        var installedDeps = new List<string>();
        var skippedDeps = new List<string>();

        // BFS recursive resolution for required Mod dependencies
        if (ch == "mod" && primaryDl.RequiredDependencyProjectIds.Count > 0)
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { projectId };
            var queue = new Queue<string>(primaryDl.RequiredDependencyProjectIds);

            while (queue.Count > 0)
            {
                var depPid = queue.Dequeue();
                if (!visited.Add(depPid)) continue;

                var depDl = await ResolveLatestDownloadAsync(depPid, instance.McVersion, loaderFilter, ct)
                    ?? await ResolveLatestDownloadAsync(depPid, instance.McVersion, null, ct);
                if (depDl is null) continue;

                var depSafeName = Path.GetFileName(depDl.FileName);
                var alreadyInstalled = (!string.IsNullOrWhiteSpace(depDl.Sha1) && existingHashes.Contains(depDl.Sha1))
                    || existingNames.Contains(depSafeName);

                if (alreadyInstalled)
                {
                    skippedDeps.Add(depSafeName);
                }
                else
                {
                    progress?.Report(new TransferProgress("自动补全前置 Mod", 45, Detail: depSafeName));
                    var depDest = Path.Combine(targetDir, depSafeName);
                    await DownloadAndVerifyFileAsync(depDl.DownloadUrl, depDest, depDl.Sha1, downloadHttp, ct);
                    installedDeps.Add(depSafeName);
                    existingNames.Add(depSafeName);
                    if (!string.IsNullOrWhiteSpace(depDl.Sha1)) existingHashes.Add(depDl.Sha1);
                }

                foreach (var nested in depDl.RequiredDependencyProjectIds)
                    if (!visited.Contains(nested)) queue.Enqueue(nested);
            }
        }

        var primarySafeName = Path.GetFileName(primaryDl.FileName);
        var primaryDest = Path.Combine(targetDir, primarySafeName);
        progress?.Report(new TransferProgress("正在下载目标资源", 75, Detail: primarySafeName));
        await DownloadAndVerifyFileAsync(primaryDl.DownloadUrl, primaryDest, primaryDl.Sha1, downloadHttp, ct);

        // Quick inspect whether downloaded Mod/Shader includes Simplified Chinese lang
        var hasChinese = CheckHasSimplifiedChinese(primaryDest, ch);
        progress?.Report(new TransferProgress("下载完成", 100, Detail: primarySafeName));

        var depSummary = installedDeps.Count > 0 || skippedDeps.Count > 0
            ? $"（自动安装 {installedDeps.Count} 个缺失前置，已跳过 {skippedDeps.Count} 个已有前置）"
            : "";

        return new ResourceInstallResult
        {
            IsSuccess = true,
            PrimaryFileName = primarySafeName,
            TargetDirectory = targetDir,
            HasChineseLang = hasChinese,
            InstalledDependencies = installedDeps,
            SkippedExistingDependencies = skippedDeps,
            Message = $"已安装「{primarySafeName}」到 {targetSubDir}/{depSummary}"
        };
    }

    private static async Task DownloadAndVerifyFileAsync(string url, string destPath, string? expectedSha1, HttpClient http, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("仅允许从 HTTPS 源下载资源。");

        var tmp = destPath + "." + Guid.NewGuid().ToString("N")[..6] + ".tmp";
        try
        {
            using var resp = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = File.Create(tmp))
            {
                await src.CopyToAsync(dst, ct);
            }

            if (!string.IsNullOrWhiteSpace(expectedSha1) && expectedSha1.Length == 40)
            {
                await using var vs = File.OpenRead(tmp);
                var actual = Convert.ToHexString(await SHA1.HashDataAsync(vs, ct));
                if (!actual.Equals(expectedSha1, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"下载文件 SHA-1 校验失败：{Path.GetFileName(destPath)}");
            }

            File.Move(tmp, destPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    private static bool CheckHasSimplifiedChinese(string archivePath, string channel)
    {
        if (channel is not ("mod" or "shader")) return true;
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            if (channel == "shader")
            {
                return zip.Entries.Any(e => e.FullName.Replace('\\', '/').EndsWith("shaders/lang/zh_cn.lang", StringComparison.OrdinalIgnoreCase));
            }
            var hasEn = zip.Entries.Any(e => e.FullName.Replace('\\', '/').EndsWith("/lang/en_us.json", StringComparison.OrdinalIgnoreCase));
            if (!hasEn) return true; // Library/API mod with no language strings doesn't need translation
            return zip.Entries.Any(e => e.FullName.Replace('\\', '/').EndsWith("/lang/zh_cn.json", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return true;
        }
    }

    private static string TranslateChineseQueryIfMatched(string? raw)
    {
        var q = (raw ?? "").Trim();
        if (string.IsNullOrWhiteSpace(q)) return "";
        foreach (var (slug, zh) in SlugToChinese)
        {
            if (zh.Contains(q, StringComparison.OrdinalIgnoreCase))
                return slug.Replace('-', ' ');
        }
        return q;
    }

    private static string FormatVersionRange(List<string> versions)
    {
        var releases = versions.Where(v => v.StartsWith("1.") || char.IsDigit(v.FirstOrDefault())).ToList();
        if (releases.Count == 0) return "全版本";
        if (releases.Count == 1) return releases[0];
        var first = releases.First();
        var last = releases.Last();
        return first == last ? first : $"{first} ~ {last}";
    }

    public static List<ExternalResourceLink> BuildExternalLinks(string projectType, string slug, string title)
    {
        var mrPath = projectType switch
        {
            "modpack" => "modpack",
            "shader" => "shader",
            "resourcepack" => "resourcepack",
            "datapack" => "datapack",
            _ => "mod"
        };

        var cfClass = projectType switch
        {
            "modpack" => "modpacks",
            "shader" => "shaders",
            "resourcepack" => "texture-packs",
            "datapack" => "data-packs",
            _ => "mc-mods"
        };

        return new List<ExternalResourceLink>
        {
            new("MC百科", "mcmod", $"https://search.mcmod.cn/s?key={Uri.EscapeDataString(title)}"),
            new("Modrinth", "modrinth", $"https://modrinth.com/{mrPath}/{Uri.EscapeDataString(slug)}"),
            new("CurseForge", "curseforge", $"https://www.curseforge.com/minecraft/search?class={cfClass}&search={Uri.EscapeDataString(title)}")
        };
    }

    private static void TryAppendLink(List<ExternalResourceLink> links, string label, string platform, JsonElement root, string prop)
    {
        if (root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String)
        {
            var url = el.GetString();
            if (!string.IsNullOrWhiteSpace(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                links.Add(new ExternalResourceLink(label, platform, url));
        }
    }
}
