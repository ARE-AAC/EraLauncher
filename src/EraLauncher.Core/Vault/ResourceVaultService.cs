using System.Diagnostics;
using EraLauncher.Core.PackUpdates;
using System.Text.Json;
using EraLauncher.Core.Config;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Maps;
using EraLauncher.Core.Modpacks;

namespace EraLauncher.Core.Vault;

internal sealed class ResourceVaultService(
    AppPaths paths,
    InstanceManager instances,
    DiscoverService discover,
    MapArchiveInstaller worlds,
    ModpackImporter importer,
    GameLaunchService launch,
    HttpClient downloadHttp)
{
    private readonly object _metaLock = new();
    private string MetaFile => PackIo.At(paths.VaultDir, "vault-meta.json");

    public IReadOnlyList<VaultItem> List(string? kindFilter = null)
    {
        lock (_metaLock) return Enumerate(kindFilter, true);
    }

    private List<VaultItem> Enumerate(string? kindFilter, bool inspect)
    {
        EnsureVaultFolders();
        Dictionary<string, VaultMetaEntry> meta;
        try { meta = LoadMeta(); }
        catch (Exception e) when (e is InvalidDataException or ArgumentException)
        {
            Trace.TraceWarning(e.Message);
            meta = new(StringComparer.OrdinalIgnoreCase); // Read-only fallback, never overwrite damaged metadata.
        }
        var kinds = string.IsNullOrWhiteSpace(kindFilter) || kindFilter.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? ResourceVaultClassifier.AllKinds
            : [ResourceVaultClassifier.NormalizeKind(kindFilter)];

        var list = new List<VaultItem>();
        foreach (var kind in kinds)
        {
            var dir = KindDir(kind);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (!ResourceVaultClassifier.IsSupportedArchive(file)) continue;
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                        list.Add(_cache.BuildItem(kind, file, meta, inspect));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Trace.TraceWarning(ex.Message); }
            }
        }
        return list.OrderByDescending(i => i.AddedUtc).ThenBy(i => i.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public VaultSummary Summary()
    {
        List<VaultItem> all;
        lock (_metaLock) all = Enumerate(null, false);
        var counts = ResourceVaultClassifier.AllKinds.ToDictionary(k => k, _ => 0, StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        foreach (var item in all)
        {
            counts[item.Kind] = counts.GetValueOrDefault(item.Kind) + 1;
            bytes += item.SizeBytes;
        }
        return new VaultSummary(all.Count, bytes, counts);
    }

    public VaultItem ImportLocalFile(
        string sourceFilePath,
        string? hintKind = null,
        string? displayName = null,
        string? sourceUrl = null,
        string? mcVersion = null,
        string? loader = null)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
            throw new FileNotFoundException("找不到要存入资源库的本地文件。", sourceFilePath);
        if (!ResourceVaultClassifier.IsSupportedArchive(sourceFilePath))
            throw new InvalidDataException("资源库仅支持 .jar / .zip / .mrpack 文件。");

        using var input = File.OpenRead(sourceFilePath);
        var kind = ResourceVaultClassifier.DetectKind(sourceFilePath, hintKind);
        return Store(input, kind, Path.GetFileName(sourceFilePath), new()
        {
            DisplayName = Clean(displayName), Loader = Clean(loader), McVersion = Clean(mcVersion),
            SourceUrl = Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) && uri.Scheme == "https"
                && uri.UserInfo.Length == 0 ? uri.GetLeftPart(UriPartial.Path) : null
        }, default);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private VaultItem Store(FileStream input, string kind, string name, VaultMetaEntry entry, CancellationToken ct)
    {
        lock (_metaLock)
        {
            EnsureVaultFolders();
            ct.ThrowIfCancellationRequested();
            var dest = VaultFiles.ResolveUniqueDestination(KindDir(kind), PackIo.Segment(name), input.Name);
            var finalName = Path.GetFileName(dest);
            bool created = !File.Exists(dest);
            if (created) Copy(input, dest, ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var map = LoadMeta();
                string key = MetaKey(kind, finalName);
                if (!map.ContainsKey(key) || created)
                {
                    map[key] = entry with { AddedUtc = DateTimeOffset.UtcNow };
                }
                var result = _cache.BuildItem(kind, dest, map, true);
                Save(map);
                return result;
            }
            catch
            {
                if (created) File.Delete(dest);
                throw;
            }
        }
    }

    private static void Copy(Stream input, string dest, CancellationToken ct) =>
        LocalFiles.Replace(dest, output =>
        {
            var buffer = new byte[81920];
            int count;
            while ((count = input.Read(buffer)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                output.Write(buffer, 0, count);
            }
            ct.ThrowIfCancellationRequested();
        }, overwrite: false);

    public async Task<VaultItem> DownloadModrinthToVaultAsync(
        string projectId,
        string channel,
        string? title,
        string? mcVersion,
        string? loader,
        IProgress<TransferProgress>? progress,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(projectId))
            throw new ArgumentException("缺少项目 ID。");

        progress?.Report(new TransferProgress("解析 Modrinth 最新文件...", 10));
        if (!ResourceVaultClassifier.IsValidKind(channel)) throw new InvalidDataException("不支持的资源分类。");
        var normKind = ResourceVaultClassifier.NormalizeKind(channel);
        var queryLoader = normKind == "mod" && !string.IsNullOrWhiteSpace(loader) && !loader.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? loader.ToLowerInvariant()
            : null;
        var resolved = await discover.ResolveLatestDownloadAsync(projectId, mcVersion, queryLoader, ct)
            ?? throw new InvalidDataException("没有符合所选版本的文件。");
        if (resolved.Sha512 == null && resolved.Sha1 == null)
            throw new InvalidDataException("缺少下载校验值。");
        var safeName = PackIo.Segment(resolved.FileName);
        if (!ResourceVaultClassifier.IsSupportedArchive(safeName)) throw new InvalidDataException("不支持的资源文件。");
        var tempFile = Path.Combine(paths.CacheDir, $"vault-{Guid.NewGuid():N}{Path.GetExtension(safeName)}");
        Directory.CreateDirectory(paths.CacheDir);
        try
        {
            var client = new ResilientDownloadClient(downloadHttp, 90);
            await client.DownloadAsync(
                [("Modrinth", resolved.DownloadUrl)],
                null,
                tempFile,
                limit: 512L << 20,
                concurrency: 4,
                (pct, msg) => progress?.Report(new TransferProgress($"正在存入资源库：{safeName}", pct, Detail: msg)),
                ct, modrinthSha1: resolved.Sha1, modrinthSha512: resolved.Sha512);
            ct.ThrowIfCancellationRequested();
            using var input = File.OpenRead(tempFile);
            if (ResourceVaultClassifier.DetectKind(tempFile, normKind) != normKind)
                throw new InvalidDataException("资源分类与下载内容不符。");
            var item = Store(input, normKind, safeName, new()
            {
                DisplayName = Clean(title), Version = resolved.VersionNumber,
                McVersion = Clean(mcVersion), Loader = queryLoader,
                SourceUrl = $"https://modrinth.com/project/{Uri.EscapeDataString(projectId)}"
            }, ct);
            progress?.Report(new TransferProgress("已存入个人资源库", 100, Detail: item.FileName));
            return item;
        }
        finally { File.Delete(tempFile); }
    }

    public async Task<VaultDeployReport> InstallToInstanceAsync(
        string instanceId,
        IReadOnlyList<VaultDeployRef> items,
        CancellationToken ct = default)
    {
        var inst = await instances.GetAsync(instanceId, ct)
            ?? throw new KeyNotFoundException("找不到目标游戏实例。");
        using var lease = launch.ReserveInstall(inst);
        var installed = new List<string>();
        var errors = new List<string>();
        int skipped = 0;

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var kind = ResourceVaultClassifier.IsValidKind(item.Kind) ? item.Kind.Trim().ToLowerInvariant()
                    : throw new InvalidDataException("不支持的资源分类。");
                var src = ResolveSafeExistingFile(kind, item.FileName);
                var name = Deploy(inst.GameDir, src, kind, ct);
                if (name == null) skipped++;
                else installed.Add(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FileNotFoundException)
            {
                errors.Add($"{item.FileName}：{ex.Message}");
            }
        }
        return new VaultDeployReport(installed.Count, skipped, installed, errors);
    }

    // Both entry points must reserve the instance before calling Deploy.
    internal string? Deploy(string gameDir, string source, string kind, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var input = File.OpenRead(source);
        if (ResourceVaultClassifier.DetectKind(source, kind) != kind)
            throw new InvalidDataException("文件内容与所选分类不符。");
        if (kind == "modpack") throw new InvalidDataException("请单独导入整合包。");
        if (kind == "datapack") throw new InvalidDataException("请选择世界，手动放入 saves/<world>/datapacks。");
        if (kind == "map")
        {
            _ = PackIo.At(gameDir, "saves");
            return worlds.Install(gameDir, source, null, ct).Name;
        }
        string sub = kind switch { "mod" => "mods", "shader" => "shaderpacks", _ => "resourcepacks" };
        var name = Path.GetFileName(source);
        var dest = PackIo.At(gameDir, sub + "/" + name);
        if (File.Exists(dest))
        {
            if (VaultFiles.FilesMatch(source, dest)) return null;
            throw new IOException("同名文件内容不同，未覆盖。");
        }
        Copy(input, dest, ct);
        return name;
    }

    public async Task<ImportResult> ImportModpackFromVaultAsync(
        string fileName,
        string? customName,
        IProgress<TransferProgress>? progress,
        CancellationToken ct = default)
    {
        var src = ResolveSafeExistingFile("modpack", fileName);
        using var input = File.OpenRead(src);
        if (ResourceVaultClassifier.DetectKind(src) != "modpack") throw new InvalidDataException("整合包格式不符。");
        var options = new ImportOptions { CustomInstanceName = string.IsNullOrWhiteSpace(customName) ? null : customName.Trim() };
        return await importer.ImportAsync(src, options, progress, ct);
    }

    public long Delete(string kind, string fileName)
    {
        lock (_metaLock)
        {
            var path = ResolveSafeExistingFile(kind, fileName);
            var size = new FileInfo(path).Length;
            var map = LoadMeta();
            map.Remove(MetaKey(kind.Trim(), fileName));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
                throw new IOException("只读文件未移除。");
            File.Move(path, temp);
            try { Save(map); }
            catch { File.Move(temp, path); throw; }
            File.Delete(temp);
            _cache.Remove(path);
            return size;
        }
    }

    public string OpenFolder(string? kind = null)
    {
        EnsureVaultFolders();
        var dir = string.IsNullOrWhiteSpace(kind) || kind.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? paths.VaultDir
            : KindDir(ResourceVaultClassifier.NormalizeKind(kind));
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
        {
            UseShellExecute = false, ArgumentList = { dir }
        });
        return dir;
    }

    private readonly VaultInspectionCache _cache = new();
    internal int Inspections => _cache.Count;

    private void EnsureVaultFolders()
    {
        Directory.CreateDirectory(paths.VaultDir);
        foreach (var k in ResourceVaultClassifier.AllKinds)
            Directory.CreateDirectory(KindDir(k));
    }

    private string KindDir(string kind) => PackIo.At(paths.VaultDir, ResourceVaultClassifier.FolderName(kind));

    private string ResolveSafeExistingFile(string kind, string fileName)
    {
        if (!ResourceVaultClassifier.IsValidKind(kind) || !ResourceVaultClassifier.IsSupportedArchive(fileName))
            throw new InvalidDataException("无效的资源分类或扩展名。");
        var path = PackIo.At(KindDir(kind), PackIo.Segment(fileName));
        if (!File.Exists(path)) throw new FileNotFoundException("找不到资源。", fileName);
        return path;
    }

    internal static string MetaKey(string kind, string fileName) => $"{kind}/{fileName}";

    private Dictionary<string, VaultMetaEntry> LoadMeta()
    {
        lock (_metaLock)
        {
            if (!File.Exists(MetaFile)) return new(StringComparer.OrdinalIgnoreCase);
            var parsed = EraJson.Read<Dictionary<string, VaultMetaEntry>>(LocalFiles.Read(MetaFile, 16 << 20));
            return new Dictionary<string, VaultMetaEntry>(parsed, StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save(Dictionary<string, VaultMetaEntry> map) =>
        LocalFiles.Write(MetaFile, JsonSerializer.Serialize(map, EraJson.File));
}
