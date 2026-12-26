using System.IO.Compression;
using EraLauncher.Core.Dlc;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Modpacks;
using static EraLauncher.Core.PackUpdates.PackIo;

namespace EraLauncher.Core.PackUpdates;

public sealed record PublishRequest(string Input, string Output, string PackId, string Name, string Version,
    string BaseUrl, string McVersion = "1.21.1", ModLoaderType LoaderType = ModLoaderType.Vanilla,
    string? LoaderVersion = null, string Changelog = "", string? Previous = null, bool Modrinth = false,
    string? DlcCatalogUrl = null, string? DlcId = null, int Tier = 1, string? RequiresPackMinVersion = null,
    string[]? ConflictsWith = null, string[]? Tags = null);

public record PublishReport(string Directory, string Manifest, string Bundle, string[] Added, string[] Updated,
    string[] Removed, int PublicHits, int PrivateSkipped, int UploadFiles, string Sha256);

public sealed class PackPublisherService(IModHashLookup? lookup = null)
{
    private static (string Source, string Output, string Prefix) Prepare(PublishRequest r, bool dlc)
    {
        if (string.IsNullOrWhiteSpace(r.Input) || string.IsNullOrWhiteSpace(r.Output) || string.IsNullOrWhiteSpace(r.Name))
            throw new ArgumentException("请选择输入和输出目录并填写名称。");
        var source = Path.GetFullPath(r.Input);
        if (Directory.Exists(Path.Combine(source, ".minecraft"))) source = At(source, ".minecraft");
        if (!Directory.Exists(source) || File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint))
            throw new DirectoryNotFoundException("输入目录不存在或为链接。");
        var output = At(Path.GetFullPath(r.Output), (dlc ? "dlc-" + Token(r.DlcId!) : "pack-" + Token(r.PackId)) + "-" + Token(r.Version));
        Token(r.PackId);
        if (!Path.GetRelativePath(source, output).StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !Path.IsPathRooted(Path.GetRelativePath(source, output)))
            throw new IOException("输出目录必须位于输入目录之外。");
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("目标版本已经生成，请更换输出目录或版本。");
        var url = new Uri(Https(r.BaseUrl));
        if (url.Query != "" || url.Fragment != "") throw new ArgumentException("下载前缀不能含有查询参数或片段。");
        return (source, output, url.AbsoluteUri.TrimEnd('/') + "/");
    }

    private static SortedDictionary<string, string> Collect(string source, bool dlc, out int skipped)
    {
        var files = new SortedDictionary<string, string>(Names);
        var mounts = DlcManagerService.Mounted(source);
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        int omitted = 0;
        void Walk(string dir)
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(dir, "*", options))
            {
                var rel = Relative(Path.GetRelativePath(source, path));
                if (Protected(rel) || mounts.Contains(rel) || Names.Equals(rel, "servers.dat") || dlc && Personal(rel)
                    || Path.GetExtension(rel).ToLowerInvariant() is ".pem" or ".key" or ".pfx" or ".exe" or ".bat" or ".ps1" or ".cmd"
                    || Path.GetFileName(rel).Equals("servers.dat_old", StringComparison.OrdinalIgnoreCase))
                {
                    omitted++;
                    continue;
                }
                if (Directory.Exists(path)) Walk(path); else files.Add(rel, path);
            }
        }
        Walk(source);
        skipped = omitted;
        return files;
    }

    private static PublishReport Finish(string stage, string output, string manifest, string bundle,
        string[] added, string[] updated, string[] removed, int hits, int skipped)
    {
        var report = new PublishReport(output, At(output, "upload/" + manifest), At(output, bundle),
            added, updated, removed, hits, skipped, Directory.GetFiles(At(stage, "upload")).Length,
            Hash(At(stage, bundle)));
        Write(At(stage, "diff-report.json"), report);
        Directory.Move(stage, output);
        return report;
    }

    public async Task<PublishReport> BuildManifestAsync(PublishRequest r, Action<PackProgress>? progress = null,
        CancellationToken ct = default)
    {
        var (source, output, prefix) = Prepare(r, false);
        var files = Collect(source, false, out var skipped);
        var old = new Dictionary<string, PackFile>(Names);
        if (!string.IsNullOrWhiteSpace(r.Previous))
        {
            var previous = ModpackUpdateService.Validate(Decode<PackManifest>(LocalFiles.Read(r.Previous, 16 << 20)));
            if (previous.PackId != r.PackId) throw new InvalidDataException("上版清单属于其他整合包。");
            old = previous.Files.ToDictionary(x => x.Path, Names);
        }
        var matches = r.Modrinth && lookup != null
            ? await lookup.ResolveBatchAsync(files.Where(x => x.Key.StartsWith("mods/", StringComparison.OrdinalIgnoreCase)
                && x.Key.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)).Select(x => x.Value), ct)
            : null;
        var stage = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var entries = new List<PackFile>();
        var added = new List<string>();
        var updated = new List<string>();
        var hits = 0;
        try
        {
            var upload = Directory.CreateDirectory(At(stage, "upload")).FullName;
            foreach (var (path, file) in files)
            {
                ct.ThrowIfCancellationRequested();
                var digest = Hash(file);
                var size = new FileInfo(file).Length;
                if (!old.TryGetValue(path, out var previous)) added.Add(path);
                else if (previous.Sha256 != digest) updated.Add(path);
                var mode = Personal(path) ? "seed-only" : "managed";
                string url;
                string[]? mirrors = null;
                if (matches != null && matches.TryGetValue(file, out var match) && new Uri(Https(match.DownloadUrl)).Host == "cdn.modrinth.com")
                {
                    url = match.DownloadUrl;
                    hits++;
                }
                else if (previous?.Sha256 == digest && previous.SizeBytes == size)
                {
                    url = previous.Url;
                    mirrors = previous.MirrorUrls;
                }
                else
                {
                    // GitHub Release assets have a flat namespace. Content names are unique
                    // even for two different mods that ship a file with the same name.
                    var asset = digest + ".bin";
                    var dest = At(upload, asset);
                    if (!File.Exists(dest)) File.Copy(file, dest);
                    if (Hash(dest) != digest) throw new IOException("打包期间文件已变化：" + path);
                    url = prefix + asset;
                }
                entries.Add(new(path, digest, size, url, mode, mirrors));
                progress?.Invoke(new("生成整合包清单", 90d * entries.Count / files.Count, path));
            }
            var manifest = ModpackUpdateService.Validate(new(1, r.PackId, r.Name, r.Version, r.McVersion, r.LoaderType,
                r.LoaderVersion, DateTimeOffset.UtcNow, r.Changelog, "0.5.0", r.DlcCatalogUrl, entries.ToArray()));
            Write(At(upload, "pack-manifest.json"), manifest);
            var bundle = old.Count == 0 ? "upload-full.zip" : "upload-delta.zip";
            ZipFile.CreateFromDirectory(upload, At(stage, bundle), CompressionLevel.Fastest, false);
            ct.ThrowIfCancellationRequested();
            return Finish(stage, output, "pack-manifest.json", bundle, added.ToArray(), updated.ToArray(),
                old.Keys.Except(files.Keys, Names).Order(Names).ToArray(), hits, skipped);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1822", Justification = "Preserve the existing public API for callers.")]
    public PublishReport BuildDlc(PublishRequest r, Action<PackProgress>? progress = null, CancellationToken ct = default)
    {
        var (source, output, prefix) = Prepare(r, true);
        var files = Collect(source, true, out var skipped);
        if (files.Count == 0) throw new InvalidDataException("目录内没有可发布内容。");
        var stage = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var upload = Directory.CreateDirectory(At(stage, "upload")).FullName;
            var fileName = $"dlc-{r.DlcId}-{r.Version}.zip";
            var zipPath = At(upload, fileName);
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                int count = 0;
                foreach (var (rel, path) in files)
                {
                    ct.ThrowIfCancellationRequested();
                    zip.CreateEntryFromFile(path, rel, CompressionLevel.Optimal);
                    progress?.Invoke(new("封装 DLC", 95d * ++count / files.Count, rel));
                }
            }
            var item = new DlcItem(r.DlcId!, r.Name, r.Version, r.Tier, r.Changelog, new FileInfo(zipPath).Length,
                prefix + Uri.EscapeDataString(fileName), Hash(zipPath), r.RequiresPackMinVersion, r.ConflictsWith, r.Tags);
            var entries = new List<DlcItem>();
            if (!string.IsNullOrWhiteSpace(r.Previous))
            {
                var previous = DlcManagerService.Validate(Decode<DlcCatalog>(LocalFiles.Read(r.Previous, 16 << 20)), r.PackId);
                entries.AddRange(previous.Items.Where(x => !Names.Equals(x.Id, r.DlcId)));
            }
            entries.Add(item);
            var catalog = DlcManagerService.Validate(new(1, r.PackId, entries.ToArray()), r.PackId);
            Write(At(upload, "dlc-catalog.json"), catalog);
            ct.ThrowIfCancellationRequested();
            return Finish(stage, output, "dlc-catalog.json", "upload/" + fileName, files.Keys.ToArray(), [], [], 0, skipped);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
}
