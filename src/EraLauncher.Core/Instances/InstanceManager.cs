using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Instances;

public sealed class InstanceManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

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
            var instRoot = Path.Combine(_paths.InstancesDir, target.Id);
            if (Directory.Exists(instRoot))
            {
                Directory.Delete(instRoot, recursive: true);
            }
        }
    }

    private static (string mcRoot, string gameDir, string? versionId, string name, string? versionJsonPath) ProbeExternalLayout(string inputDir)
    {
        // Case 1: User selected a folder containing ".minecraft"
        var dotMc = Path.Combine(inputDir, ".minecraft");
        if (Directory.Exists(dotMc))
        {
            var versionsDir = Path.Combine(dotMc, "versions");
            if (Directory.Exists(versionsDir))
            {
                var bestVersion = PickBestVersionDir(versionsDir);
                if (bestVersion is not null)
                {
                    var verName = Path.GetFileName(bestVersion);
                    var verJson = Path.Combine(bestVersion, verName + ".json");
                    var hasIsolatedMods = Directory.Exists(Path.Combine(bestVersion, "mods")) || Directory.Exists(Path.Combine(bestVersion, "config"));
                    return (dotMc, hasIsolatedMods ? bestVersion : dotMc, verName, verName, File.Exists(verJson) ? verJson : null);
                }
            }
            return (dotMc, dotMc, null, Path.GetFileName(inputDir), null);
        }

        // Case 2: User selected ".minecraft" directly
        if (Path.GetFileName(inputDir).Equals(".minecraft", StringComparison.OrdinalIgnoreCase))
        {
            var versionsDir = Path.Combine(inputDir, "versions");
            var bestVersion = Directory.Exists(versionsDir) ? PickBestVersionDir(versionsDir) : null;
            if (bestVersion is not null)
            {
                var verName = Path.GetFileName(bestVersion);
                var verJson = Path.Combine(bestVersion, verName + ".json");
                var hasIsolatedMods = Directory.Exists(Path.Combine(bestVersion, "mods")) || Directory.Exists(Path.Combine(bestVersion, "config"));
                return (inputDir, hasIsolatedMods ? bestVersion : inputDir, verName, verName, File.Exists(verJson) ? verJson : null);
            }
            return (inputDir, inputDir, null, Path.GetFileName(Path.GetDirectoryName(inputDir) ?? inputDir), null);
        }

        // Case 3: User selected a specific versions/<name> folder directly
        var ownName = Path.GetFileName(inputDir);
        var ownJson = Path.Combine(inputDir, ownName + ".json");
        var parentDir = Path.GetDirectoryName(inputDir);
        if (File.Exists(ownJson) && parentDir is not null && Path.GetFileName(parentDir).Equals("versions", StringComparison.OrdinalIgnoreCase))
        {
            var mcRoot = Path.GetDirectoryName(parentDir) ?? inputDir;
            return (mcRoot, inputDir, ownName, ownName, ownJson);
        }

        // Case 4: Generic game folder containing mods/ or config/
        return (inputDir, inputDir, null, ownName, File.Exists(ownJson) ? ownJson : null);
    }

    private static string? PickBestVersionDir(string versionsDir)
    {
        var dirs = Directory.GetDirectories(versionsDir);
        if (dirs.Length == 0) return null;
        return dirs
            .OrderByDescending(d => Directory.Exists(Path.Combine(d, "mods")) ? Directory.GetFiles(Path.Combine(d, "mods"), "*.jar").Length : 0)
            .ThenByDescending(d => File.Exists(Path.Combine(d, Path.GetFileName(d) + ".json")) ? 1 : 0)
            .First();
    }

    private static (string? mcVersion, ModLoaderType loaderType, string? loaderVersion) ParseVersionJson(string? jsonPath)
    {
        if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath))
            return (null, ModLoaderType.Vanilla, null);

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var root = doc.RootElement;
            string? mcVer = null;
            if (root.TryGetProperty("inheritsFrom", out var inh) && inh.ValueKind == JsonValueKind.String)
                mcVer = inh.GetString();
            else if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                mcVer = ExtractMcVersionFromId(idEl.GetString());

            var loaderType = ModLoaderType.Vanilla;
            string? loaderVer = null;

            // 1. Check arguments.game (--fml.neoForgeVersion / --fml.forgeVersion / --fml.mcVersion)
            if (root.TryGetProperty("arguments", out var argsEl) &&
                argsEl.ValueKind == JsonValueKind.Object &&
                argsEl.TryGetProperty("game", out var gameArgs) &&
                gameArgs.ValueKind == JsonValueKind.Array)
            {
                var argStrings = gameArgs.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString() ?? "")
                    .ToList();
                for (var i = 0; i < argStrings.Count - 1; i++)
                {
                    if (argStrings[i].Equals("--fml.neoForgeVersion", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.NeoForge;
                        loaderVer = argStrings[i + 1];
                    }
                    else if (argStrings[i].Equals("--fml.forgeVersion", StringComparison.OrdinalIgnoreCase) && loaderType == ModLoaderType.Vanilla)
                    {
                        loaderType = ModLoaderType.Forge;
                        loaderVer = argStrings[i + 1];
                    }
                    else if (argStrings[i].Equals("--fml.mcVersion", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(mcVer))
                    {
                        mcVer = argStrings[i + 1];
                    }
                }
            }

            if (root.TryGetProperty("patches", out var patches) && patches.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in patches.EnumerateArray())
                {
                    var pid = p.TryGetProperty("id", out var idp) ? idp.GetString() : null;
                    var pver = p.TryGetProperty("version", out var vp) ? vp.GetString() : null;
                    if (pid == "game" && !string.IsNullOrWhiteSpace(pver)) mcVer = pver;
                    else if (pid == "neoforge") { loaderType = ModLoaderType.NeoForge; loaderVer = pver; }
                    else if (pid == "forge") { loaderType = ModLoaderType.Forge; loaderVer = pver; }
                    else if (pid == "fabric") { loaderType = ModLoaderType.Fabric; loaderVer = pver; }
                    else if (pid == "quilt") { loaderType = ModLoaderType.Quilt; loaderVer = pver; }
                }
            }

            if (loaderType == ModLoaderType.Vanilla && root.TryGetProperty("libraries", out var libs) && libs.ValueKind == JsonValueKind.Array)
            {
                foreach (var lib in libs.EnumerateArray())
                {
                    if (!lib.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String) continue;
                    var coord = nameEl.GetString() ?? "";
                    if (coord.StartsWith("net.neoforged:neoforge:", StringComparison.OrdinalIgnoreCase) ||
                        coord.StartsWith("net.neoforged.fancymodloader:", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.NeoForge;
                        loaderVer = coord.Split(':').ElementAtOrDefault(2);
                        break;
                    }
                    if (coord.StartsWith("net.minecraftforge:forge:", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.Forge;
                        loaderVer = coord.Split(':').ElementAtOrDefault(2);
                        break;
                    }
                    if (coord.StartsWith("net.fabricmc:fabric-loader:", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.Fabric;
                        loaderVer = coord.Split(':').ElementAtOrDefault(2);
                        break;
                    }
                    if (coord.StartsWith("org.quiltmc:quilt-loader:", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.Quilt;
                        loaderVer = coord.Split(':').ElementAtOrDefault(2);
                        break;
                    }
                }
            }

            return (mcVer, loaderType, loaderVer);
        }
        catch
        {
            return (null, ModLoaderType.Vanilla, null);
        }
    }

    private static string? ExtractMcVersionFromId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var m = Regex.Match(id, @"1\.\d+(\.\d+)?");
        return m.Success ? m.Value : null;
    }

    private static (int? memoryMb, string? jvmArgs) ReadExternalLauncherHints(string rootDir, string gameDir)
    {
        int? mem = null;
        string? jvm = null;

        // Check hmcl.json
        var hmclPath = Path.Combine(rootDir, "hmcl.json");
        if (File.Exists(hmclPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(hmclPath));
                if (doc.RootElement.TryGetProperty("configurations", out var cfgs) && cfgs.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in cfgs.EnumerateObject())
                    {
                        if (prop.Value.TryGetProperty("global", out var g) && g.ValueKind == JsonValueKind.Object)
                        {
                            if (g.TryGetProperty("maxMemory", out var mm) && mm.TryGetInt32(out var mb)) mem = mb;
                            if (g.TryGetProperty("vmArgs", out var va) && va.ValueKind == JsonValueKind.String) jvm = va.GetString();
                        }
                    }
                }
            }
            catch { }
        }

        // Check PCL/Setup.ini
        var pclSetup = Path.Combine(rootDir, "PCL", "Setup.ini");
        if (File.Exists(pclSetup))
        {
            var text = ReadTextSmartEncoding(pclSetup);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("VersionAdvanceJvm:", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(jvm))
                    jvm = line[(line.IndexOf(':') + 1)..].Trim();
                else if (line.StartsWith("LaunchRamCustom:", StringComparison.OrdinalIgnoreCase) && mem is null)
                {
                    if (int.TryParse(line[(line.IndexOf(':') + 1)..].Trim(), out var parsed) && parsed >= 1024)
                        mem = parsed;
                }
            }
        }

        // Check version-level PCL Setup.ini
        var verPclSetup = Path.Combine(gameDir, "PCL", "Setup.ini");
        if (File.Exists(verPclSetup))
        {
            var text = ReadTextSmartEncoding(verPclSetup);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("VersionAdvanceJvm:", StringComparison.OrdinalIgnoreCase))
                    jvm = line[(line.IndexOf(':') + 1)..].Trim();
            }
        }

        return (mem, jvm);
    }

    public static string ReadTextSmartEncoding(string filePath)
    {
        return DecodeBytesSmart(File.ReadAllBytes(filePath));
    }

    public static string DecodeBytesSmart(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        try
        {
            var utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return utf8Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding("GB18030").GetString(bytes);
        }
    }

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

    private async Task SaveInstanceMetadataFileAsync(string instRoot, EraInstance instance, CancellationToken ct)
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
}
