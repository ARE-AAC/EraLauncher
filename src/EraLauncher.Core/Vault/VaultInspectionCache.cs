using EraLauncher.Core.Maintenance;

namespace EraLauncher.Core.Vault;

// The catalog lock owns this cache. Never retain Base64 icons, descriptions or dependencies.
internal sealed class VaultInspectionCache
{
    internal sealed record Row(long Size, DateTime Written, DateTime Created, string? DisplayName,
        string? Loader, string? Version, bool HasChineseLang);

    private readonly Dictionary<string, Row> _entries = new(StringComparer.OrdinalIgnoreCase);
    internal int Count { get; private set; }

    internal Row Get(FileInfo fi)
    {
        if (_entries.TryGetValue(fi.FullName, out var row) && fi.LastWriteTimeUtc == row.Written
            && fi.Length == row.Size && fi.CreationTimeUtc == row.Created) return row;
        var mod = ModJarInspector.Summary(fi.FullName);
        Count++;
        if (_entries.Count >= 4096) _entries.Clear();
        return _entries[fi.FullName] = new(fi.Length, fi.LastWriteTimeUtc, fi.CreationTimeUtc,
            mod.DisplayName, mod.Loader, mod.Version, mod.HasChineseLang);
    }

    internal void Remove(string path) => _entries.Remove(path);

    internal VaultItem BuildItem(string kind, string filePath, Dictionary<string, VaultMetaEntry> meta, bool inspect)
    {
        var fi = new FileInfo(filePath);
        meta.TryGetValue(ResourceVaultService.MetaKey(kind, fi.Name), out var m);
        string display = m?.DisplayName ?? Path.GetFileNameWithoutExtension(fi.Name);
        string? loader = m?.Loader;
        string? version = m?.Version;
        bool hasZh = false;

        if (inspect && kind == "mod")
        {
            var inspected = Get(fi);
            if (!string.IsNullOrWhiteSpace(inspected.DisplayName) && string.IsNullOrWhiteSpace(m?.DisplayName))
                display = inspected.DisplayName;
            loader ??= inspected.Loader;
            version ??= inspected.Version;
            hasZh = inspected.HasChineseLang;
        }

        return new VaultItem
        {
            Kind = kind,
            FileName = fi.Name,
            FilePath = fi.FullName,
            SizeBytes = fi.Length,
            AddedUtc = m?.AddedUtc is { Year: > 2000 } dt ? dt : fi.LastWriteTimeUtc,
            DisplayName = display,
            Loader = loader,
            Version = version,
            McVersion = m?.McVersion,
            SourceUrl = m?.SourceUrl,
            HasChineseLang = hasZh
        };
    }
}
