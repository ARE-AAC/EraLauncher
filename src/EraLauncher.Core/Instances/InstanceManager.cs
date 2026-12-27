using static EraLauncher.Core.Instances.ExternalInstanceProbe;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Instances;

public sealed class InstanceManager : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = EraJson.File;
    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private string RegistryFile => Path.Combine(_paths.InstancesDir, "registry.json");

    public InstanceManager(AppPaths paths)
    {
        _paths = paths;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public async Task<IReadOnlyList<EraInstance>> ListAsync(CancellationToken ct = default)
    {
        var list = await LoadRegistryRawAsync(ct);
        var enriched = new List<EraInstance>(list.Count);
        foreach (var inst in list)
        {
            enriched.Add(EnrichCountsAndTheme(inst));
        }

        return enriched
            .OrderByDescending(i => i.LastPlayedUtc ?? i.CreatedUtc)
            .ToList();
    }

    public async Task<EraInstance?> GetAsync(string instanceId, CancellationToken ct = default)
    {
        var list = await LoadRegistryRawAsync(ct);
        var match = list.FirstOrDefault(i => i.Id.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        return match is null ? null : EnrichCountsAndTheme(match);
    }

    public async Task<EraInstance> CreateAsync(CreateInstanceRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("实例名称不能为空。", nameof(request));

        _paths.EnsureDirectories();
        var id = BuildInstanceId(request.Name);
        var instRoot = Path.Combine(_paths.InstancesDir, id);
        var mcDir = Path.Combine(instRoot, ".minecraft");
        Directory.CreateDirectory(mcDir);
        Directory.CreateDirectory(Path.Combine(mcDir, "mods"));
        Directory.CreateDirectory(Path.Combine(mcDir, "shaderpacks"));
        Directory.CreateDirectory(Path.Combine(mcDir, "resourcepacks"));
        Directory.CreateDirectory(Path.Combine(mcDir, "saves"));
        Directory.CreateDirectory(Path.Combine(instRoot, "dlc_store"));
        Directory.CreateDirectory(Path.Combine(instRoot, "dlc_vault_saves"));
        Directory.CreateDirectory(Path.Combine(instRoot, "backups"));

        var instance = new EraInstance
        {
            Id = id,
            Name = request.Name.Trim(),
            McVersion = request.McVersion.Trim(),
            LoaderType = request.LoaderType,
            LoaderVersion = request.LoaderVersion?.Trim(),
            MinecraftRootDir = mcDir,
            GameDir = mcDir,
            IsExternalManaged = false,
            MemoryMb = Math.Clamp(request.MemoryMb, 1024, 65536),
            JvmArgs = request.JvmArgs,
            Theme = request.Theme,
            CreatedUtc = DateTimeOffset.UtcNow
        };

        await SaveInstanceMetadataFileAsync(instRoot, instance, ct);

        var list = await LoadRegistryRawAsync(ct);
        list.Add(instance);
        await SaveRegistryRawAsync(list, ct);

        return EnrichCountsAndTheme(instance);
    }

    public async Task<EraInstance> AdoptExternalDirectoryAsync(string rootOrVersionDir, string? customName = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rootOrVersionDir) || !Directory.Exists(rootOrVersionDir))
            throw new DirectoryNotFoundException($"找不到目录：{rootOrVersionDir}");

        _paths.EnsureDirectories();
        var fullInput = Path.GetFullPath(rootOrVersionDir);

        var (mcRoot, gameDir, versionId, detectedName, versionJsonPath) = ProbeExternalLayout(fullInput);
        var (mcVer, loaderType, loaderVer) = ParseVersionJson(versionJsonPath);

        var (memFromMeta, jvmFromMeta) = ReadExternalLauncherHints(fullInput, gameDir);
        var theme = ReadThemeFile(gameDir) ?? ReadThemeFile(fullInput) ?? BuildBuiltinThemeIfBohemia(customName ?? detectedName);

        var finalName = !string.IsNullOrWhiteSpace(customName) ? customName.Trim() : detectedName;
        var list = await LoadRegistryRawAsync(ct);

        // Reuse existing registration if same GameDir was already adopted
        var existing = list.FirstOrDefault(i => i.GameDir.Equals(gameDir, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return EnrichCountsAndTheme(existing);
        }

        var instance = new EraInstance
        {
            Id = BuildInstanceId(finalName),
            Name = finalName,
            McVersion = mcVer ?? "1.21.1",
            LoaderType = loaderType,
            LoaderVersion = loaderVer,
            MinecraftRootDir = mcRoot,
            GameDir = gameDir,
            VersionId = versionId,
            IsExternalManaged = true,
            MemoryMb = memFromMeta ?? 5120,
            JvmArgs = jvmFromMeta,
            Theme = theme,
            CreatedUtc = DateTimeOffset.UtcNow
        };

        list.Add(instance);
        await SaveRegistryRawAsync(list, ct);
        return EnrichCountsAndTheme(instance);
    }

    public async Task<EraInstance> UpdateSettingsAsync(string instanceId, InstanceSettingsPatch patch, CancellationToken ct = default)
    {
        var list = await LoadRegistryRawAsync(ct);
        var idx = list.FindIndex(i => i.Id.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
            throw new KeyNotFoundException($"未找到实例：{instanceId}");

        var current = list[idx];
        var updated = current with
        {
            Name = string.IsNullOrWhiteSpace(patch.Name) ? current.Name : patch.Name.Trim(),
            MemoryMb = patch.MemoryMb.HasValue ? Math.Clamp(patch.MemoryMb.Value, 1024, 65536) : current.MemoryMb,
            JvmArgs = patch.JvmArgs ?? current.JvmArgs,
            JavaPath = patch.JavaPath ?? current.JavaPath,
            UpdateManifestUrl = patch.UpdateManifestUrl ?? current.UpdateManifestUrl,
            Theme = patch.Theme ?? current.Theme
        };

        list[idx] = updated;
        await SaveRegistryRawAsync(list, ct);
        return EnrichCountsAndTheme(updated);
    }

    internal async Task<EraInstance> SetPackAsync(string id, PackMetadata meta, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            var list = JsonSerializer.Deserialize<List<EraInstance>>(await File.ReadAllTextAsync(RegistryFile, ct), JsonOptions)
                ?? throw new InvalidDataException("实例注册表为空。");
            var index = list.FindIndex(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (index < 0) throw new KeyNotFoundException("实例不存在。");
            var old = list[index];
            var item = old with { UpdateManifestUrl = meta.Source, PackId = meta.PackId, PackVersion = meta.Version,
                DlcCatalogUrl = meta.Catalog, McVersion = meta.Mc, LoaderType = meta.Loader,
                LoaderVersion = meta.LoaderVersion, VersionId = meta.VersionId };
            list[index] = item;
            var path = PackIo.At(_paths.InstancesDir, PackIo.Segment(old.Id) + "/era.instance.json");
            if (!old.IsExternalManaged) LocalFiles.Write(path, JsonSerializer.Serialize(item, JsonOptions));
            try { LocalFiles.Write(RegistryFile, JsonSerializer.Serialize(list, JsonOptions)); }
            catch
            {
                if (!old.IsExternalManaged) LocalFiles.Write(path, JsonSerializer.Serialize(old, JsonOptions));
                throw;
            }
            return EnrichCountsAndTheme(item);
        }
        finally { _ioLock.Release(); }
    }

    public async Task MarkPlayedAsync(string instanceId, CancellationToken ct = default)
    {
        var list = await LoadRegistryRawAsync(ct);
        var idx = list.FindIndex(i => i.Id.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;

        list[idx] = list[idx] with { LastPlayedUtc = DateTimeOffset.UtcNow };
        await SaveRegistryRawAsync(list, ct);
    }

    public async Task DeleteAsync(string instanceId, bool deleteDiskFiles, CancellationToken ct = default)
    {
        var list = await LoadRegistryRawAsync(ct);
        var target = list.FirstOrDefault(i => i.Id.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (target is null) return;

        list.Remove(target);
        await SaveRegistryRawAsync(list, ct);

        if (deleteDiskFiles && !target.IsExternalManaged)
        {
            var instRoot = LocalFiles.Child(_paths.InstancesDir, target.Id);
            if (Directory.Exists(instRoot))
            {
                Directory.Delete(instRoot, recursive: true);
            }
        }
    }

    public static string ReadTextSmartEncoding(string filePath) => LegacyText.ReadTextSmartEncoding(filePath);
    public static string DecodeBytesSmart(byte[] bytes) => LegacyText.DecodeBytesSmart(bytes);

    private static EraThemeConfig? ReadThemeFile(string dir)
    {
        var themePath = Path.Combine(dir, "era-theme.json");
        if (!File.Exists(themePath)) return null;
        try
        {
            return JsonSerializer.Deserialize<EraThemeConfig>(File.ReadAllText(themePath), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static EraThemeConfig? BuildBuiltinThemeIfBohemia(string name)
    {
        if (name.Contains("波西米亚", StringComparison.OrdinalIgnoreCase) || name.Contains("Bohemia", StringComparison.OrdinalIgnoreCase))
        {
            return new EraThemeConfig
            {
                AccentColor = "#D4A44C",
                SurfaceTint = "#1A1510",
                Tagline = "1403 波西米亚中世纪写实历史冒险"
            };
        }
        return null;
    }

    private static EraInstance EnrichCountsAndTheme(EraInstance inst)
    {
        var modCount = CountFilesSafe(Path.Combine(inst.GameDir, "mods"), "*.jar");
        var shaderCount = CountEntriesSafe(Path.Combine(inst.GameDir, "shaderpacks"));
        var rpCount = CountEntriesSafe(Path.Combine(inst.GameDir, "resourcepacks"));
        var dlcRoot = Path.Combine(Path.GetDirectoryName(inst.GameDir) ?? inst.GameDir, "dlc_store");
        var dlcCount = Directory.Exists(dlcRoot) ? Directory.GetDirectories(dlcRoot).Length : 0;

        var store = Path.Combine(inst.GameDir, ".era-dlc", "store");
        if (Directory.Exists(store)) dlcCount += Directory.GetDirectories(store).Length;
        var diskTheme = ReadThemeFile(inst.GameDir);
        return inst with
        {
            ModCount = modCount,
            ShaderCount = shaderCount,
            ResourcePackCount = rpCount,
            DlcCount = dlcCount,
            Theme = diskTheme ?? inst.Theme ?? BuildBuiltinThemeIfBohemia(inst.Name)
        };
    }

    private static int CountFilesSafe(string dir, string pattern)
    {
        if (!Directory.Exists(dir)) return 0;
        try { return Directory.GetFiles(dir, pattern).Length; }
        catch { return 0; }
    }

    private static int CountEntriesSafe(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        try
        {
            return Directory.GetFiles(dir, "*.zip").Length + Directory.GetDirectories(dir).Length;
        }
        catch { return 0; }
    }

    private static string BuildInstanceId(string name)
    {
        var safe = Regex.Replace(name.Trim(), @"[^\p{L}\p{N}_-]+", "-").Trim('-');
        if (string.IsNullOrWhiteSpace(safe)) safe = "instance";
        if (safe.Length > 28) safe = safe[..28];
        return $"{safe}-{Guid.NewGuid().ToString("N")[..6]}";
    }

    private static async Task SaveInstanceMetadataFileAsync(string instRoot, EraInstance instance, CancellationToken ct)
    {
        var metaPath = Path.Combine(instRoot, "era.instance.json");
        var json = JsonSerializer.Serialize(instance, JsonOptions);
        await File.WriteAllTextAsync(metaPath, json, Encoding.UTF8, ct);
    }

    private async Task<List<EraInstance>> LoadRegistryRawAsync(CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            _paths.EnsureDirectories();
            if (!File.Exists(RegistryFile)) return new List<EraInstance>();
            try
            {
                await using var stream = File.OpenRead(RegistryFile);
                return await JsonSerializer.DeserializeAsync<List<EraInstance>>(stream, JsonOptions, ct) ?? new List<EraInstance>();
            }
            catch (JsonException)
            {
                try { File.Copy(RegistryFile, RegistryFile + ".corrupt.bak", overwrite: true); } catch { }
                return new List<EraInstance>();
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task SaveRegistryRawAsync(List<EraInstance> list, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            _paths.EnsureDirectories();
            var tmp = RegistryFile + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            var json = JsonSerializer.Serialize(list, JsonOptions);
            await File.WriteAllTextAsync(tmp, json, Encoding.UTF8, ct);
            File.Move(tmp, RegistryFile, overwrite: true);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Dispose() => _ioLock.Dispose();
}
