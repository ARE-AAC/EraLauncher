using System.IO.Compression;
using System.Text.Json;

namespace EraLauncher.Core.Maintenance;

public static partial class ModJarInspector
{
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
        var bytes = LocalFiles.ReadBytes(entry, MaxIconBytes);
        if (bytes.Length < 24 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            || !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8)
            || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) is 0 or > 2048
            || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) is 0 or > 2048) return null;
        return "data:image/png;base64," + Convert.ToBase64String(bytes);
    }

    private static (bool HasZh, int KeyCount) CountZhLangKeys(ZipArchive zip)
    {
        bool has = false;
        int keys = 0;
        long budget = 8 << 20;
        foreach (var entry in zip.Entries)
        {
            if (!ZhLangEntry.IsMatch(entry.FullName.Replace('\\', '/'))) continue;
            has = true;
            if (entry.Length > MaxMetaBytes || entry.Length > budget) continue;
            budget -= entry.Length;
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
}
