using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EraLauncher.Core.Maintenance;

/// <summary>
/// Reads local metadata (NeoForge / Forge TOML, Fabric / Quilt JSON, legacy mcmod.info,
/// MANIFEST.MF version, embedded icon PNG, dependencies, and zh_cn language presence)
/// directly from an installed mod JAR without launching Minecraft.
/// </summary>
public static class ModJarInspector
{
    private const int MaxMetaBytes = 512 * 1024;
    private const int MaxIconBytes = 512 * 1024;
    private static readonly Regex ZhLangEntry = new(@"^assets/[a-z0-9_.-]+/lang/zh_cn\.json$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static InstalledModDetail Inspect(string jarPath, bool enabled)
    {
        var info = new FileInfo(jarPath);
        if (!info.Exists)
            throw new FileNotFoundException($"找不到 Mod 文件：{Path.GetFileName(jarPath)}");

        var sha1 = ComputeSha1(jarPath);
        var fileName = info.Name;
        var fallbackName = StripModExtension(fileName);

        string loader = "Unknown";
        string modId = "";
        string displayName = fallbackName;
        string version = "";
        string authors = "";
        string license = "";
        string description = "";
        string? homepage = null;
        string? issueUrl = null;
        string? iconPath = null;
        string? iconDataUrl = null;
        bool hasZh = false;
        int zhKeys = 0;
        var deps = new List<ModDependencyInfo>();

        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            ReadArchiveMetadata(zip,
                ref loader, ref modId, ref displayName, ref version, ref authors, ref license,
                ref description, ref homepage, ref issueUrl, ref iconPath, deps);

            iconDataUrl = TryReadIconDataUrl(zip, iconPath);

            // Handle Jar-in-Jar library wrappers (e.g. Kotlin for Forge) whose mods.toml lives inside META-INF/jarjar/*.jar
            if (loader == "Unknown")
            {
                foreach (var nested in zip.Entries
                    .Where(e => e.FullName.Replace('\\', '/').StartsWith("META-INF/jarjar/", StringComparison.OrdinalIgnoreCase)
                             && e.FullName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
                             && e.Length is > 64 and <= 8 * 1024 * 1024)
                    .Take(8))
                {
                    try
                    {
                        using var ms = new MemoryStream();
                        using (var ns = nested.Open()) ns.CopyTo(ms);
                        ms.Position = 0;
                        using var innerZip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
                        ReadArchiveMetadata(innerZip,
                            ref loader, ref modId, ref displayName, ref version, ref authors, ref license,
                            ref description, ref homepage, ref issueUrl, ref iconPath, deps);
                        if (loader != "Unknown")
                        {
                            iconDataUrl ??= TryReadIconDataUrl(innerZip, iconPath);
                            break;
                        }
                    }
                    catch { }
                }
            }

            if (string.IsNullOrWhiteSpace(displayName))
                displayName = !string.IsNullOrWhiteSpace(modId) ? modId : fallbackName;

            (hasZh, zhKeys) = CountZhLangKeys(zip);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException)
        {
            description = $"无法完整解析 JAR 元数据（可能损坏或非标准压缩包）：{ex.Message}";
        }

        var searchKey = string.IsNullOrWhiteSpace(displayName) ? fallbackName : displayName;
        var mcmodUrl = $"https://search.mcmod.cn/s?key={Uri.EscapeDataString(searchKey)}";

        return new InstalledModDetail(
            FileName: fileName,
            FilePath: info.FullName,
            SizeBytes: info.Length,
            Enabled: enabled,
            LastModifiedUtc: info.LastWriteTimeUtc,
            Sha1: sha1,
            Loader: loader,
            ModId: modId,
            DisplayName: displayName,
            Version: version,
            Authors: authors,
            License: license,
            Description: description.Trim(),
            HomepageUrl: SanitizeHttps(homepage),
            IssueUrl: SanitizeHttps(issueUrl),
            IconDataUrl: iconDataUrl,
            HasChineseLang: hasZh,
            LangKeyCount: zhKeys,
            Dependencies: deps,
            ModrinthUrl: null,
            McmodSearchUrl: mcmodUrl);
    }

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private static void ReadArchiveMetadata(
        ZipArchive zip,
        ref string loader, ref string modId, ref string displayName, ref string version, ref string authors,
        ref string license, ref string description, ref string? homepage, ref string? issueUrl,
        ref string? iconPath, List<ModDependencyInfo> deps)
    {
        var manifestVersion = ReadManifestVersion(zip);

        if (FindEntry(zip, "META-INF/neoforge.mods.toml") is { } neoToml)
        {
            loader = "NeoForge";
            ParseModsToml(ReadText(neoToml), manifestVersion,
                ref modId, ref displayName, ref version, ref authors, ref license,
                ref description, ref homepage, ref issueUrl, ref iconPath, deps);
        }
        else if (FindEntry(zip, "META-INF/mods.toml") is { } forgeToml)
        {
            loader = "Forge / NeoForge";
            ParseModsToml(ReadText(forgeToml), manifestVersion,
                ref modId, ref displayName, ref version, ref authors, ref license,
                ref description, ref homepage, ref issueUrl, ref iconPath, deps);
        }
        else if (FindEntry(zip, "fabric.mod.json") is { } fabricJson)
        {
            loader = "Fabric";
            ParseFabricJson(ReadText(fabricJson),
                ref modId, ref displayName, ref version, ref authors, ref license,
                ref description, ref homepage, ref issueUrl, ref iconPath, deps);
        }
        else if (FindEntry(zip, "quilt.mod.json") is { } quiltJson)
        {
            loader = "Quilt";
            ParseQuiltJson(ReadText(quiltJson),
                ref modId, ref displayName, ref version, ref authors, ref license,
                ref description, ref homepage, ref issueUrl, ref iconPath, deps);
        }
        else if (FindEntry(zip, "mcmod.info") is { } mcmodInfo)
        {
            loader = "Forge (Legacy)";
            ParseLegacyMcmodInfo(ReadText(mcmodInfo),
                ref modId, ref displayName, ref version, ref authors,
                ref description, ref homepage, ref iconPath);
        }

        if (string.IsNullOrWhiteSpace(version) && !string.IsNullOrWhiteSpace(manifestVersion))
            version = manifestVersion;
    }

    private static void ParseModsToml(
        string toml, string? manifestVersion,
        ref string modId, ref string displayName, ref string version, ref string authors,
        ref string license, ref string description, ref string? homepage, ref string? issueUrl,
        ref string? iconPath, List<ModDependencyInfo> deps)
    {
        license = MatchTomlString(toml, "license") ?? license;
        issueUrl = MatchTomlString(toml, "issueTrackerURL") ?? issueUrl;

        var modsBlockMatch = Regex.Match(toml, @"\[\[mods\]\]([\s\S]*?)(?=\r?\n\[\[|\z)", RegexOptions.None, RegexTimeout);
        var inlineModsMatch = modsBlockMatch.Success
            ? Match.Empty
            : Regex.Match(toml, @"(?m)^\s*mods\s*=\s*\[\s*\{([\s\S]*?)\}", RegexOptions.None, RegexTimeout);
        var modsBlock = modsBlockMatch.Success
            ? modsBlockMatch.Groups[1].Value
            : (inlineModsMatch.Success ? inlineModsMatch.Groups[1].Value : toml);
        var allowInline = inlineModsMatch.Success;

        modId = MatchTomlString(modsBlock, "modId", allowInline) ?? modId;
        displayName = MatchTomlString(modsBlock, "displayName", allowInline) ?? displayName;
        version = MatchTomlString(modsBlock, "version", allowInline) ?? version;
        if (version.Contains("${file.jarVersion}", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(manifestVersion))
            version = manifestVersion;
        authors = MatchTomlString(modsBlock, "authors", allowInline) ?? authors;
        description = MatchTomlMultiline(modsBlock, "description") ?? MatchTomlString(modsBlock, "description", allowInline) ?? description;
        homepage = MatchTomlString(modsBlock, "displayURL", allowInline) ?? homepage;
        iconPath = MatchTomlString(modsBlock, "logoFile", allowInline) ?? iconPath;

        var depBlocks = Regex.Matches(toml, @"\[\[dependencies\.[^\]]+\]\]([\s\S]*?)(?=\r?\n\[\[|\z)", RegexOptions.None, RegexTimeout);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in depBlocks)
        {
            var body = m.Groups[1].Value;
            var depId = MatchTomlString(body, "modId");
            if (string.IsNullOrWhiteSpace(depId) || !seen.Add(depId)) continue;
            var range = MatchTomlString(body, "versionRange") ?? "*";
            var typeStr = MatchTomlString(body, "type");
            var mandatoryRaw = Regex.Match(body, @"(?m)^\s*mandatory\s*=\s*(true|false)\b", RegexOptions.IgnoreCase, RegexTimeout);
            bool mandatory = typeStr is not null
                ? typeStr.Equals("required", StringComparison.OrdinalIgnoreCase)
                : (!mandatoryRaw.Success || mandatoryRaw.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase));
            deps.Add(new ModDependencyInfo(depId, range, mandatory));
        }
    }

    private static void ParseFabricJson(
        string json,
        ref string modId, ref string displayName, ref string version, ref string authors,
        ref string license, ref string description, ref string? homepage, ref string? issueUrl,
        ref string? iconPath, List<ModDependencyInfo> deps)
    {
        using var doc = JsonDocument.Parse(json, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return;

        modId = GetJsonString(root, "id") ?? modId;
        displayName = GetJsonString(root, "name") ?? displayName;
        version = GetJsonString(root, "version") ?? version;
        description = GetJsonString(root, "description") ?? description;
        license = ReadStringOrArray(root, "license");
        authors = ReadAuthors(root);

        if (root.TryGetProperty("icon", out var iconEl))
        {
            if (iconEl.ValueKind == JsonValueKind.String) iconPath = iconEl.GetString();
            else if (iconEl.ValueKind == JsonValueKind.Object)
                iconPath = iconEl.EnumerateObject().Select(p => p.Value.GetString()).LastOrDefault(v => !string.IsNullOrWhiteSpace(v));
        }
        if (root.TryGetProperty("contact", out var contact) && contact.ValueKind == JsonValueKind.Object)
        {
            homepage = GetJsonString(contact, "homepage") ?? GetJsonString(contact, "sources");
            issueUrl = GetJsonString(contact, "issues");
        }
        if (root.TryGetProperty("depends", out var depends) && depends.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in depends.EnumerateObject())
                deps.Add(new ModDependencyInfo(p.Name, p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "*" : p.Value.ToString(), true));
        }
    }

    private static void ParseQuiltJson(
        string json,
        ref string modId, ref string displayName, ref string version, ref string authors,
        ref string license, ref string description, ref string? homepage, ref string? issueUrl,
        ref string? iconPath, List<ModDependencyInfo> deps)
    {
        using var doc = JsonDocument.Parse(json, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (!doc.RootElement.TryGetProperty("quilt_loader", out var ql) || ql.ValueKind != JsonValueKind.Object) return;
        modId = GetJsonString(ql, "id") ?? modId;
        version = GetJsonString(ql, "version") ?? version;
        if (ql.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            displayName = GetJsonString(meta, "name") ?? displayName;
            description = GetJsonString(meta, "description") ?? description;
            license = ReadStringOrArray(meta, "license");
            if (meta.TryGetProperty("contributors", out var c) && c.ValueKind == JsonValueKind.Object)
                authors = string.Join(", ", c.EnumerateObject().Select(p => p.Name));
            if (meta.TryGetProperty("icon", out var iconEl) && iconEl.ValueKind == JsonValueKind.String)
                iconPath = iconEl.GetString();
            if (meta.TryGetProperty("contact", out var contact) && contact.ValueKind == JsonValueKind.Object)
            {
                homepage = GetJsonString(contact, "homepage") ?? GetJsonString(contact, "sources");
                issueUrl = GetJsonString(contact, "issues");
            }
        }
        if (ql.TryGetProperty("depends", out var depArr) && depArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in depArr.EnumerateArray())
            {
                if (d.ValueKind == JsonValueKind.Object && GetJsonString(d, "id") is { } id)
                    deps.Add(new ModDependencyInfo(id, GetJsonString(d, "versions") ?? "*", true));
            }
        }
    }

    private static void ParseLegacyMcmodInfo(
        string json,
        ref string modId, ref string displayName, ref string version, ref string authors,
        ref string description, ref string? homepage, ref string? iconPath)
    {
        using var doc = JsonDocument.Parse(json, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var first = doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0
            ? doc.RootElement[0]
            : (doc.RootElement.TryGetProperty("modList", out var ml) && ml.ValueKind == JsonValueKind.Array && ml.GetArrayLength() > 0 ? ml[0] : default);
        if (first.ValueKind != JsonValueKind.Object) return;
        modId = GetJsonString(first, "modid") ?? modId;
        displayName = GetJsonString(first, "name") ?? displayName;
        version = GetJsonString(first, "version") ?? version;
        description = GetJsonString(first, "description") ?? description;
        homepage = GetJsonString(first, "url") ?? homepage;
        iconPath = GetJsonString(first, "logoFile") ?? iconPath;
        authors = ReadStringOrArray(first, "authorList");
    }

    private static string? TryReadIconDataUrl(ZipArchive zip, string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath)) return null;
        var clean = iconPath.Trim().TrimStart('/', '\\').Replace('\\', '/');
        var entry = FindEntry(zip, clean);
        if (entry == null || entry.Length is <= 16 or > MaxIconBytes) return null;
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var bytes = ms.ToArray();
        if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
            return null;
        return "data:image/png;base64," + Convert.ToBase64String(bytes);
    }

    private static (bool HasZh, int KeyCount) CountZhLangKeys(ZipArchive zip)
    {
        bool has = false;
        int keys = 0;
        foreach (var entry in zip.Entries)
        {
            if (!ZhLangEntry.IsMatch(entry.FullName.Replace('\\', '/'))) continue;
            has = true;
            if (entry.Length > 4 << 20) continue;
            try
            {
                using var doc = JsonDocument.Parse(ReadText(entry), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    keys += doc.RootElement.EnumerateObject().Count();
            }
            catch { }
        }
        return (has, keys);
    }

    private static string? ReadManifestVersion(ZipArchive zip)
    {
        if (FindEntry(zip, "META-INF/MANIFEST.MF") is not { } mf) return null;
        var text = ReadText(mf);
        var m = Regex.Match(text, @"(?m)^(?:Implementation-Version|Specification-Version):\s*(.+?)\s*$", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive zip, string relPath)
        => zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals(relPath, StringComparison.OrdinalIgnoreCase));

    private static string ReadText(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxMetaBytes) return "";
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string? MatchTomlMultiline(string block, string key)
    {
        var m = Regex.Match(block, $@"(?m)^\s*{Regex.Escape(key)}\s*=\s*(?:'''([\s\S]*?)'''|""""""([\s\S]*?)"""""")", RegexOptions.None, RegexTimeout);
        if (!m.Success) return null;
        var val = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        return val.Trim();
    }

    private static string? MatchTomlString(string block, string key, bool allowInline = false)
    {
        var anchor = allowInline ? @"(?:^|[,\{\s])" : @"(?m)^\s*";
        var m = Regex.Match(block, $@"{anchor}{Regex.Escape(key)}\s*=\s*(?:""((?:\\.|[^""\r\n])*)""|'([^'\r\n]*)')", RegexOptions.None, RegexTimeout);
        if (!m.Success) return null;
        var raw = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        return m.Groups[1].Success ? UnescapeTomlString(raw).Trim() : raw.Trim();
    }

    private static string UnescapeTomlString(string raw)
    {
        if (!raw.Contains('\\')) return raw;
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '\\' || i + 1 >= raw.Length) { sb.Append(raw[i]); continue; }
            switch (raw[++i])
            {
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case '"': sb.Append('"'); break;
                case '\\': sb.Append('\\'); break;
                case 'u' when i + 4 < raw.Length && int.TryParse(raw.AsSpan(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out var cp):
                    sb.Append((char)cp);
                    i += 4;
                    break;
                default:
                    sb.Append('\\').Append(raw[i]);
                    break;
            }
        }
        return sb.ToString();
    }

    private static string? GetJsonString(JsonElement obj, string prop)
        => obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString()?.Trim() : null;

    private static string ReadStringOrArray(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el)) return "";
        if (el.ValueKind == JsonValueKind.String) return el.GetString()?.Trim() ?? "";
        if (el.ValueKind == JsonValueKind.Array)
            return string.Join(", ", el.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
        return "";
    }

    private static string ReadAuthors(JsonElement root)
    {
        if (!root.TryGetProperty("authors", out var el) || el.ValueKind != JsonValueKind.Array) return "";
        var names = new List<string>();
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s) names.Add(s);
            else if (item.ValueKind == JsonValueKind.Object && GetJsonString(item, "name") is { Length: > 0 } n) names.Add(n);
        }
        return string.Join(", ", names);
    }

    private static string StripModExtension(string fileName)
    {
        if (fileName.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase)) return fileName[..^".jar.disabled".Length];
        if (fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) return fileName[..^".jar".Length];
        return fileName;
    }

    private static string? SanitizeHttps(string? raw)
        => !string.IsNullOrWhiteSpace(raw) && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri.AbsoluteUri
            : null;

    private static string ComputeSha1(string path)
    {
        using var fs = File.OpenRead(path);
#pragma warning disable CA5350 // Modrinth SHA-1 file lookup identifier; not a cryptographic security boundary
        return Convert.ToHexString(SHA1.HashData(fs)).ToLowerInvariant();
#pragma warning restore CA5350
    }
}
