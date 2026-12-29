using System.IO.Compression;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.PackUpdates;
using EraLauncher.Core.Updates;
using static EraLauncher.Core.PackUpdates.PackIo;

namespace EraLauncher.Core.Dlc;

public record DlcCatalog(int SchemaVersion, string PackId, DlcItem[] Items);
public record DlcItem(string Id, string Name, string Version, int Tier, string Summary, long SizeBytes,
    string ArchiveUrl, string Sha256, string? RequiresPackMinVersion = null, string[]? ConflictsWith = null, string[]? Tags = null);
public record DlcMount(string Path, string Sha256, MaterializeMode Mode);
public record DlcEntry(DlcItem Item, bool Enabled, DlcMount[] Mounts, string[] Worlds);
public record DlcOverview(DlcItem[] Catalog, DlcEntry[] Installed, string[] Worlds, string[] Vault);
internal record DlcState(string PackId, List<DlcEntry> Entries);

public sealed class DlcManagerService(AppPaths paths, ConfigStore config, InstanceManager instances, HttpClient http)
{
    private readonly PackTransport _net = new(paths, config, http);
    private static string Home(string game) => At(game, ".era-dlc");
    private static string State(string game) => At(Home(game), "state.json");
    private static string Store(string game, string id) => At(Home(game), "store/" + Token(id));
    private static string Vault(string game, string id) => At(Home(game), "vault_saves/" + Token(id));
    private static string Catalog(string game) => At(Home(game), "dlc-catalog.json");
    private static string[] Worlds(string folder) => Directory.Exists(folder)
        ? Directory.EnumerateDirectories(folder).Where(x => !File.GetAttributes(x).HasFlag(FileAttributes.ReparsePoint))
            .Select(x => Path.GetFileName(x)!).Order(Names).ToArray() : [];

    internal static HashSet<string> Mounted(string game) =>
        (Read<DlcState>(State(game))?.Entries ?? []).Where(x => x.Enabled).SelectMany(x => x.Mounts)
            .Select(m => Relative(m.Path)).ToHashSet(Names);

    internal static DlcCatalog Validate(DlcCatalog catalog, string packId)
    {
        if (catalog.SchemaVersion != 1 || catalog.PackId != packId || catalog.Items == null)
            throw new InvalidDataException("DLC 目录版本或整合包 ID 不匹配。");
        var ids = new HashSet<string>(Names);
        foreach (var item in catalog.Items)
        {
            if (!ids.Add(Token(item.Id)) || item.Tier is < 1 or > 3 || item.SizeBytes is <= 0 or > 8L << 30 ||
                string.IsNullOrWhiteSpace(item.Name)) throw new InvalidDataException("DLC 标识重复或参数无效。");
            Token(item.Version); Digest(item.Sha256); Https(item.ArchiveUrl);
            foreach (var id in item.ConflictsWith ?? []) Token(id);
        }
        return catalog;
    }

    private async Task<T> Locked<T>(string id, Func<EraInstance, DlcState, Task<T>> work, CancellationToken ct)
    {
        var probe = await instances.GetAsync(id, ct) ?? throw new KeyNotFoundException("未找到实例。");
        var gate = GateFor(probe.GameDir);
        await gate.WaitAsync(ct);
        try
        {
            var i = await instances.GetAsync(id, ct) ?? throw new KeyNotFoundException("未找到实例。");
            if (i.PackId == null) throw new InvalidOperationException("请先完成一次订阅安装或更新。");
            if (File.Exists(At(i.GameDir, ".era-pack/pending.json"))) throw new IOException("请先恢复中断的整合包更新。");
            var state = Read<DlcState>(State(i.GameDir)) ?? new(i.PackId, []);
            if (state.PackId != i.PackId) throw new InvalidDataException("DLC 状态属于其他整合包。");
            return await work(i, state);
        }
        finally { gate.Release(); }
    }

    private static DlcOverview Overview(EraInstance i, DlcState state)
    {
        var catalog = Read<DlcCatalog>(Catalog(i.GameDir));
        var items = catalog == null ? [] : Validate(catalog, state.PackId).Items;
        return new(items, state.Entries.ToArray(), Worlds(At(i.GameDir, "saves")),
            state.Entries.SelectMany(x => Worlds(Vault(i.GameDir, x.Item.Id)).Select(w => x.Item.Id + "/" + w)).ToArray());
    }

    public Task<DlcOverview> ListAsync(string id, CancellationToken ct = default) =>
        Locked(id, (i, s) => Task.FromResult(Overview(i, s)), ct);

    public Task<DlcOverview> SyncCatalogAsync(string id, CancellationToken ct = default) =>
        Locked(id, async (i, s) =>
        {
            var url = i.DlcCatalogUrl ?? throw new InvalidOperationException("整合包未提供 DLC 目录。");
            var catalog = await _net.Document<DlcCatalog>(url, c => Validate(c, s.PackId), ct);
            Write(Catalog(i.GameDir), catalog);
            return Overview(i, s);
        }, ct);

    private static DlcEntry? Installed(DlcState state, string id) => state.Entries.SingleOrDefault(x => Names.Equals(x.Item.Id, id));
    private static void Save(string game, DlcState state, DlcEntry entry)
    {
        state.Entries.RemoveAll(x => Names.Equals(x.Item.Id, entry.Item.Id));
        state.Entries.Add(entry);
        Write(State(game), state);
    }

    private static void CheckWorld(string game, DlcState state, string dlc, string name)
    {
        if (!Directory.Exists(At(game, "saves/" + Segment(name)))) throw new IOException("找不到世界：" + name);
        if (state.Entries.Any(x => !Names.Equals(x.Item.Id, dlc) && x.Worlds.Contains(name, Names)))
            throw new InvalidOperationException("该世界已绑定其他重型 DLC：" + name);
    }

    public Task<DlcOverview> BindSaveAsync(string id, string dlcId, string world, CancellationToken ct = default) =>
        Locked(id, (i, s) =>
        {
            var entry = Installed(s, dlcId);
            if (entry is not { Enabled: true, Item.Tier: 3 }) throw new InvalidOperationException("只能绑定已启用的三级 DLC。");
            CheckWorld(i.GameDir, s, dlcId, world);
            Save(i.GameDir, s, entry with { Worlds = entry.Worlds.Append(world).Distinct(Names).ToArray() });
            return Task.FromResult(Overview(i, s));
        }, ct);

    private static string Payload(string path)
    {
        var p = Relative(path);
        if (Protected(p) || Personal(p)) throw new InvalidDataException("DLC 包含保护路径：" + p);
        return p;
    }

    private static DlcMount[] Unpack(string archive, string staging, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(archive);
        var seen = new HashSet<string>(Names);
        var files = new List<DlcMount>();
        long remaining = 16L << 30;
        if (zip.Entries.Count > 50000) throw new InvalidDataException("DLC 文件过多。");
        foreach (var item in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (item.FullName.EndsWith('/')) { Payload(item.FullName.TrimEnd('/')); continue; }
            var p = Payload(item.FullName);
            if (!seen.Add(p) || (remaining -= item.Length) < 0 || (item.ExternalAttributes >> 16 & 0xf000) == 0xa000)
                throw new InvalidDataException("DLC 含重复条目、符号链接或解压体积异常。");
            var dest = At(staging, p);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using (var output = new FileStream(dest, FileMode.CreateNew))
            using (var input = item.Open())
            {
                var block = new byte[81920];
                int n;
                while ((n = input.Read(block)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    if (output.Length + n > item.Length) throw new InvalidDataException("DLC 长度异常。");
                    output.Write(block, 0, n);
                }
                if (output.Length != item.Length) throw new InvalidDataException("DLC 条目被截断。");
            }
            files.Add(new(p, Hash(dest), MaterializeMode.CopiedFallback));
        }
        return files.Count > 0 ? files.ToArray() : throw new InvalidDataException("DLC 没有有效载荷。");
    }

    private static DlcMount Mount(string store, string game, DlcMount m)
    {
        var src = At(store, Payload(m.Path));
        var dest = At(game, m.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if (CasAssetStore.CreateHardLinkNative(dest, src))
            return m with { Mode = MaterializeMode.HardLinked };
        File.Copy(src, dest, false);
        return m with { Mode = MaterializeMode.CopiedFallback };
    }

    // Tier 2 stores a directory snapshot, but never traverses a link or a protected tree.
    private static void Snapshot(string game, DlcItem item, DlcMount[] mounts, CancellationToken ct)
    {
        if (item.Tier != 2) return;
        var folder = At(game, ".era-backups/dlc-" + item.Id + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        foreach (var root in mounts.Select(m => m.Path.Split('/')[0]).Distinct(Names))
        {
            var source = At(game, root);
            var opts = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
            IEnumerable<string> paths = Directory.Exists(source) ? Directory.EnumerateFiles(source, "*", opts)
                : File.Exists(source) ? [source] : [];
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                var rel = Relative(Path.GetRelativePath(game, path));
                if (!Protected(rel))
                {
                    var dest = At(folder, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    if (!CasAssetStore.CreateHardLinkNative(dest, path))
                        Copy(path, dest);
                }
            }
        }
        Write(At(folder, ".snapshot.json"), mounts);
    }

    private static void MoveWorlds(string from, string to, IEnumerable<string> names, Stack<Action> undo)
    {
        var moves = names.Select(name => (Src: At(from, Segment(name)), Dest: At(to, Segment(name)))).ToArray();
        foreach (var (src, dest) in moves)
            if (!Directory.Exists(src) || Directory.Exists(dest) || File.Exists(dest))
                throw new IOException("世界缺失或目标重名，操作已停止：" + Path.GetFileName(src));
        foreach (var (src, dest) in moves)
        {
            Directory.CreateDirectory(to);
            Directory.Move(src, dest);
            undo.Push(() => Directory.Move(dest, src));
        }
    }

    private static void Revert(Stack<Action> undo)
    {
        var errors = new List<Exception>();
        while (undo.TryPop(out var action))
        {
            try { action(); } catch (Exception ex) { errors.Add(ex); }
        }
        if (errors.Count > 0) throw new AggregateException("DLC 回滚遇到文件冲突，请检查隔离仓。", errors);
    }

    public Task<DlcOverview> EnableAsync(string id, string dlcId, string[]? worlds = null,
        Action<PackProgress>? report = null, CancellationToken ct = default) => Locked(id, async (i, state) =>
    {
        var game = i.GameDir;
        var existing = Installed(state, dlcId);
        if (existing?.Enabled == true) return Overview(i, state);
        var item = existing?.Item ?? Overview(i, state).Catalog.SingleOrDefault(x => Names.Equals(x.Id, dlcId))
            ?? throw new KeyNotFoundException("请先同步 DLC 目录。");
        Validate(new(1, state.PackId, [item]), state.PackId);
        if (item.RequiresPackMinVersion is { Length: > 0 } min && UpdateService.IsNewerVersion(min, i.PackVersion))
            throw new InvalidOperationException("此 DLC 需要整合包版本 ≥ " + min);
        foreach (var other in state.Entries.Where(x => x.Enabled))
            if ((item.ConflictsWith ?? []).Contains(other.Item.Id, Names) || (other.Item.ConflictsWith ?? []).Contains(item.Id, Names))
                throw new InvalidOperationException("与已启用 DLC 冲突：" + other.Item.Name);
        if (worlds?.Length > 0 && item.Tier != 3) throw new InvalidOperationException("只有三级 DLC 可以绑定世界。");
        foreach (var world in worlds ?? []) CheckWorld(game, state, item.Id, world);
        var store = Store(game, item.Id);
        var work = At(Home(game), "stage-" + Guid.NewGuid().ToString("N"));
        var undo = new Stack<Action>();
        try
        {
            var mounts = existing?.Mounts;
            if (mounts == null)
            {
                var archive = await _net.Acquire(new(item.Id, item.Sha256, item.SizeBytes, item.ArchiveUrl), work,
                    n => report?.Invoke(new("下载 DLC", n * 75d / item.SizeBytes, item.Name)), ct);
                var staging = At(work, "payload");
                mounts = Unpack(archive, staging, ct);
                Directory.CreateDirectory(Path.GetDirectoryName(store)!);
                Directory.Move(staging, store);
                undo.Push(() => Directory.Move(store, staging));
            }
            var ledger = Read<Ledger>(At(game, ".era-pack/ledger.json"));
            var occupied = new HashSet<string>(ledger?.Managed.Keys.AsEnumerable() ?? [], Names);
            occupied.UnionWith(Mounted(game));
            foreach (var m in mounts)
            {
                var dest = At(game, Payload(m.Path));
                if (occupied.Contains(m.Path) || File.Exists(dest) || Directory.Exists(dest))
                    throw new IOException("DLC 路径与本体、玩家文件或其他 DLC 冲突：" + m.Path);
                if (Hash(At(store, m.Path)) != m.Sha256) throw new IOException("隔离仓内容已变化：" + m.Path);
            }
            Snapshot(game, item, mounts, ct);
            report?.Invoke(new("挂载 DLC", 90, item.Name));
            var mounted = new List<DlcMount>();
            foreach (var m in mounts)
            {
                ct.ThrowIfCancellationRequested();
                mounted.Add(Mount(store, game, m));
                undo.Push(() => { var p = At(game, m.Path); File.Delete(p); Prune(game, p); });
            }
            if (item.Tier == 3) MoveWorlds(Vault(game, item.Id), At(game, "saves"), existing?.Worlds ?? [], undo);
            ct.ThrowIfCancellationRequested();
            Save(game, state, new(item, true, mounted.ToArray(), (existing?.Worlds ?? []).Concat(worlds ?? []).Distinct(Names).ToArray()));
        }
        catch { Revert(undo); throw; }
        finally { if (Directory.Exists(work)) Directory.Delete(work, true); }
        return Overview(i, state);
    }, ct);

    public Task<DlcOverview> DisableAsync(string id, string dlcId, string[]? confirmedWorlds = null, CancellationToken ct = default) =>
        Locked(id, (i, state) =>
        {
            var entry = Installed(state, dlcId);
            if (entry?.Enabled != true) return Task.FromResult(Overview(i, state));
            var game = i.GameDir;
            var item = entry.Item;
            if (item.Tier == 3 && (confirmedWorlds == null || !entry.Worlds.ToHashSet(Names).SetEquals(confirmedWorlds)))
                throw new InvalidOperationException("请重新核对并确认所有受影响的世界。");
            var store = Store(game, item.Id);
            foreach (var m in entry.Mounts)
            {
                if (Existing(At(game, Payload(m.Path))) != m.Sha256 || Existing(At(store, m.Path)) != m.Sha256)
                    throw new IOException("挂载文件缺失或已被修改，保留原状：" + m.Path);
            }
            Snapshot(game, item, entry.Mounts, ct);
            var undo = new Stack<Action>();
            try
            {
                if (item.Tier == 3) MoveWorlds(At(game, "saves"), Vault(game, item.Id), entry.Worlds, undo);
                foreach (var m in entry.Mounts)
                {
                    ct.ThrowIfCancellationRequested();
                    var dest = At(game, m.Path);
                    File.Delete(dest);
                    undo.Push(() => Mount(store, game, m));
                    Prune(game, dest);
                }
                ct.ThrowIfCancellationRequested();
                Save(game, state, entry with { Enabled = false });
            }
            catch { Revert(undo); throw; }
            return Task.FromResult(Overview(i, state));
        }, ct);
}
