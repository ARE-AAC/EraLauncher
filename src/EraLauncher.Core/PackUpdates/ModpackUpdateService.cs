using EraLauncher.Core.Config;
using EraLauncher.Core.Dlc;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Updates;
using static EraLauncher.Core.PackUpdates.PackIo;

namespace EraLauncher.Core.PackUpdates;

public sealed class ModpackUpdateService(AppPaths paths, ConfigStore config, InstanceManager instances, HttpClient http)
{
    private readonly PackTransport _net = new(paths, config, http);
    private static string Book(string game) => At(game, ".era-pack/ledger.json");
    private static string Pending(string game) => At(game, ".era-pack/pending.json");
    private static string Backup(string game, string id) => At(game, ".era-backups/" + Segment(id));
    private static string Stamp(string version) => Token(version) + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", System.Globalization.CultureInfo.InvariantCulture);
    private async Task<EraInstance> Get(string id, CancellationToken ct)
    {
        var inst = await instances.GetAsync(id, ct) ?? throw new KeyNotFoundException("实例不存在。");
        var pending = Read<Recovery>(Pending(inst.GameDir));
        if (pending == null) return inst;
        await RestoreInterrupted(inst, pending);
        return (await instances.GetAsync(id, ct))!;
    }

    public static string ResolveSource(string source) => Source(source);

    internal static PackManifest Validate(PackManifest m)
    {
        if (m.SchemaVersion != 1 || m.PublishedAt == default || m.Changelog == null || m.Files is null || m.Files.Length > 50000 || string.IsNullOrWhiteSpace(m.Name)
            || !Enum.IsDefined(m.LoaderType) || string.IsNullOrWhiteSpace(m.MinLauncherVersion))
            throw new InvalidDataException("整合包清单版本或字段无效。");
        Token(m.PackId); Token(m.Version); Token(m.McVersion);
        if (!string.IsNullOrEmpty(m.LoaderVersion)) Token(m.LoaderVersion);
        if (!Version.TryParse(m.MinLauncherVersion.TrimStart('v', 'V'), out _) ||
            UpdateService.IsNewerVersion(m.MinLauncherVersion, UpdateService.CurrentVersion))
            throw new InvalidDataException($"需要启动器 {m.MinLauncherVersion} 或更高版本。");
        if (m.DlcCatalogUrl != null) Https(m.DlcCatalogUrl);
        var seen = new HashSet<string>(Names);
        var sizes = new Dictionary<string,long>();
        var files = new List<PackFile>();
        foreach (var f in m.Files)
        {
            var path = Relative(f.Path);
            var hash = Digest(f.Sha256);
            if (f.SizeBytes is < 0 or > 16L << 30 || !seen.Add(path) || f.Mode is not ("managed" or "seed-only") ||
                sizes.TryGetValue(hash, out var n) && n != f.SizeBytes)
                throw new InvalidDataException("清单路径重复、大小或模式无效：" + path);
            sizes[hash] = f.SizeBytes;
            foreach (var url in f.MirrorUrls ?? []) Https(url);
            files.Add(f with { Path = path, Url = Https(f.Url), Sha256 = hash });
        }
        return m with { Files = files.ToArray() };
    }

    private async Task<T> Locked<T>(string? instanceId, Func<Task<T>> action, CancellationToken ct)
    {
        var gameDir = string.IsNullOrWhiteSpace(instanceId) ? null : (await instances.GetAsync(instanceId, ct))?.GameDir;
        var gate = GateFor(gameDir);
        await gate.WaitAsync(ct);
        try { return await action(); }
        finally { gate.Release(); }
    }

    public Task<EraInstance> BindAsync(string instanceId, string source, CancellationToken ct = default) => Locked(instanceId, async () =>
    {
        var i = await Get(instanceId, ct);
        var url = Source(source);
        var manifest = await _net.Document<PackManifest>(url, Validate, ct);
        if (i.PackId != null && manifest.PackId != i.PackId) throw new InvalidDataException("已安装的整合包 ID 不同，请新建实例。");
        return await instances.SetPackAsync(i.Id, PackMetadata.From(i) with { Source = url }, ct);
    }, ct);

    public Task<EraInstance> UnbindAsync(string instanceId, CancellationToken ct = default) => Locked(instanceId, async () =>
    {
        var i = await Get(instanceId, ct);
        return await instances.SetPackAsync(i.Id, PackMetadata.From(i) with { Source = null }, ct);
    }, ct);

    public Task<EraInstance> InstallFromManifestAsync(string source, Action<PackProgress>? report = null,
        CancellationToken ct = default) => Locked(null, async () =>
    {
        var url = Source(source);
        var m = await _net.Document<PackManifest>(url, Validate, ct);
        var inst = await instances.CreateAsync(new CreateInstanceRequest { Name = m.Name, McVersion = m.McVersion,
            LoaderType = m.LoaderType, LoaderVersion = m.LoaderVersion }, ct);
        try
        {
            inst = await instances.SetPackAsync(inst.Id, PackMetadata.From(inst) with { Source = url }, ct);
            return await Apply(inst, m, Plan(inst, m, ct), report, ct);
        }
        catch
        {
            // Do not recursively remove a live game directory: a player may already have
            // copied content into the newly registered instance while downloads ran.
            if (!File.Exists(Pending(inst.GameDir)))
            {
                var entries = Directory.EnumerateFiles(inst.GameDir, "*", new EnumerationOptions {
                    RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false });
                if (!entries.Any()) await instances.DeleteAsync(inst.Id, false, CancellationToken.None);
            }
            throw;
        }
    }, ct);

    private Task<PackManifest> Fetch(EraInstance i, CancellationToken ct) =>
        _net.Document<PackManifest>(Source(i.UpdateManifestUrl ?? throw new InvalidOperationException("请先绑定订阅源。")), Validate, ct);

    private record Delta(PackUpdatePlan View, Ledger? Old, Dictionary<string,string> Next, Change[] Changes);
    private Delta Plan(EraInstance i, PackManifest m, CancellationToken ct)
    {
        var old = Read<Ledger>(Book(i.GameDir));
        if (old?.Version != i.PackVersion || old?.PackId != i.PackId || old != null && old.PackId != m.PackId)
            throw new InvalidDataException("账本与实例或订阅源不匹配，已停止操作。");
        var prior = new Dictionary<string, string>(old?.Managed ?? [], Names);
        var managed = new Dictionary<string, string>(Names);
        var mounts = DlcManagerService.Mounted(i.GameDir);
        var changes = new List<Change>();
        var skipped = new HashSet<string>(Names);
        var need = new HashSet<string>();
        long bytes = 0;
        var wanted = new HashSet<string>(Names);
        foreach (var f in m.Files)
        {
            ct.ThrowIfCancellationRequested();
            var p = f.Path;
            wanted.Add(p);
            bool seed = f.Mode == "seed-only";
            if (Protected(p) || Personal(p) && !seed || mounts.Contains(p)) { skipped.Add(p); continue; }
            var target = At(i.GameDir, p);
            if (Directory.Exists(target)) throw new IOException("目标为目录：" + p);
            if (seed && (old != null || File.Exists(target))) { skipped.Add(p); continue; }
            var local = Existing(target);
            // A matching, untracked file is still the player's property.
            if (local != null && (!prior.TryGetValue(p, out var prev) || prev != local))
            {
                skipped.Add(p);
                continue;
            }
            if (!seed) managed[p] = f.Sha256;
            if (local == f.Sha256) continue;
            changes.Add(new(p, local, f.Sha256, seed));
            if (need.Add(f.Sha256) && _net.Cached(f.Sha256, f.SizeBytes) == null) bytes += f.SizeBytes;
        }
        foreach (var (key, hash) in prior)
        {
            ct.ThrowIfCancellationRequested();
            var p = Relative(key);
            if (wanted.Contains(p)) continue;
            if (Protected(p) || Personal(p) || mounts.Contains(p)) { skipped.Add(p); continue; }
            if (Existing(At(i.GameDir, p)) is not { } actual) continue;
            if (actual == Digest(hash)) changes.Add(new(p, actual, null));
            else skipped.Add(p);
        }
        var fingerprint = LocalFiles.Hash(Encode(new { i.Id, i.UpdateManifestUrl, m, old, changes, skipped }));
        var view = new PackUpdatePlan(m.PackId, m.Name, old?.Version, m.Version, m.McVersion, m.LoaderType,
            m.LoaderVersion, m.Changelog, changes.Where(x => x.Before == null).Select(x => x.Path).ToArray(),
            changes.Where(x => x.Before != null && x.After != null).Select(x => x.Path).ToArray(),
            changes.Where(x => x.After == null).Select(x => x.Path).ToArray(), skipped.ToArray(), bytes,
            m.Files.Sum(f => f.SizeBytes) - bytes, fingerprint);
        return new(view, old, managed, changes.ToArray());
    }

    // The play screen needs just a release hint, not a full scan of every local JAR.
    public async Task<object> PeekAsync(string instanceId, CancellationToken ct = default)
    {
        var i = await instances.GetAsync(instanceId, ct) ?? throw new KeyNotFoundException("实例不存在。");
        var m = await Fetch(i, ct);
        bool newer = i.PackId == m.PackId && UpdateService.IsNewerVersion(m.Version, i.PackVersion);
        return new { hasUpdate = newer, currentVersion = i.PackVersion, m.Version };
    }

    public Task<PackUpdatePlan> CheckAsync(string instanceId, CancellationToken ct = default) => Locked(instanceId, async () =>
    {
        var i = await Get(instanceId, ct);
        return Plan(i, await Fetch(i, ct), ct).View;
    }, ct);

    public Task<EraInstance> ApplyAsync(string instanceId, string fingerprint, Action<PackProgress>? report = null,
        CancellationToken ct = default) => Locked(instanceId, async () =>
    {
        var i = await Get(instanceId, ct);
        var m = await Fetch(i, ct);
        var plan = Plan(i, m, ct);
        if (plan.View.Fingerprint != fingerprint) throw new IOException("更新源或本地文件已变化，请重新预览。");
        return await Apply(i, m, plan, report, ct);
    }, ct);

    private async Task<EraInstance> Apply(EraInstance i, PackManifest m, Delta plan, Action<PackProgress>? report, CancellationToken ct)
    {
        var work = At(i.GameDir, ".era-pack/stage-" + Guid.NewGuid().ToString("N"));
        var inputs = new Dictionary<string,string>(Names);
        var files = m.Files.ToDictionary(x => x.Path, Names);
        var downloads = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var uniqueFiles = plan.Changes
                .Where(c => c.After != null)
                .Select(c => files[c.Path])
                .GroupBy(f => f.Sha256, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToArray();
            if (uniqueFiles.Length > 0)
            {
                long totalBytes = Math.Max(1, uniqueFiles.Sum(f => f.SizeBytes));
                var perFileBytes = new long[uniqueFiles.Length];
                int completedFiles = 0;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long lastEmitMs = -1000;
                var emitGate = new object();

                void EmitProgress(string currentFile, bool force = false)
                {
                    if (report is null) return;
                    long now = sw.ElapsedMilliseconds;
                    lock (emitGate)
                    {
                        if (!force && now - lastEmitMs < 150) return;
                        lastEmitMs = now;
                        long sum = 0;
                        for (int idx = 0; idx < perFileBytes.Length; idx++) sum += Volatile.Read(ref perFileBytes[idx]);
                        double pct = Math.Min(88, sum * 88d / totalBytes);
                        double speedMbps = sum / 1048576.0 / Math.Max(0.2, sw.Elapsed.TotalSeconds);
                        string speedText = speedMbps >= 1.0 ? $"{speedMbps:F1} MB/s" : $"{speedMbps * 1024.0:F0} KB/s";
                        string name = Path.GetFileName(currentFile);
                        report(new("后台更新整合包", pct,
                            $"{Volatile.Read(ref completedFiles)}/{uniqueFiles.Length} 文件 · {sum / 1048576.0:F1}/{totalBytes / 1048576.0:F1} MB · {speedText} · {name}"));
                    }
                }

                int maxParallel = await _net.FileConcurrencyAsync(ct);
                var indexed = uniqueFiles.Select((file, idx) => (file, idx));
                await Parallel.ForEachAsync(indexed, new ParallelOptions { MaxDegreeOfParallelism = maxParallel, CancellationToken = ct }, async (item, token) =>
                {
                    var (file, idx) = item;
                    var source = await _net.Acquire(file, work, count =>
                    {
                        Volatile.Write(ref perFileBytes[idx], Math.Min(file.SizeBytes, count));
                        EmitProgress(file.Path);
                    }, token);
                    Volatile.Write(ref perFileBytes[idx], file.SizeBytes);
                    downloads[file.Sha256] = source;
                    Interlocked.Increment(ref completedFiles);
                    EmitProgress(file.Path, force: true);
                });
            }
            foreach (var change in plan.Changes.Where(c => c.After != null))
                inputs[change.Path] = downloads[files[change.Path].Sha256];
            var prev = PackMetadata.From(i);
            var next = prev with { PackId = m.PackId, Version = m.Version, Catalog = m.DlcCatalogUrl, Mc = m.McVersion,
                Loader = m.LoaderType, LoaderVersion = m.LoaderVersion,
                VersionId = prev.Mc == m.McVersion && prev.Loader == m.LoaderType && prev.LoaderVersion == m.LoaderVersion ? prev.VersionId : null };
            var id = Stamp(prev.Version ?? "initial");
            var recovery = new Recovery(new(id, prev.Version, m.Version, DateTimeOffset.UtcNow), prev, plan.Old, plan.Changes);
            report?.Invoke(new("备份与提交", 90, m.Version));
            var ledger = new Ledger(m.PackId, m.Version, plan.Old == null ? null : id, plan.Next);
            return await Commit(i, recovery, next, ledger, inputs, ct);
        }
        finally { if (Directory.Exists(work)) Directory.Delete(work, true); }
    }

    private static void VerifyChange(string game, Change change, HashSet<string> mounted)
    {
        var p = Relative(change.Path);
        if (Protected(p) || Personal(p) && !change.Seed || mounted.Contains(p) ||
            Existing(At(game, p)) != change.Before)
            throw new IOException("文件已变动或被保护：" + p);
    }

    private async Task<EraInstance> Commit(EraInstance i, Recovery undo, PackMetadata meta, Ledger ledger,
        Dictionary<string,string> inputs, CancellationToken ct)
    {
        var game = i.GameDir;
        var folder = Backup(game, undo.Backup.Id);
        var mounted = DlcManagerService.Mounted(game);
        if (Directory.Exists(folder)) throw new IOException("备份目录已存在。");
        foreach (var c in undo.Changes)
        {
            ct.ThrowIfCancellationRequested();
            VerifyChange(game, c, mounted);
            if (c.Before != null)
            {
                var backup = At(folder, "files/" + c.Path);
                Copy(At(game, c.Path), backup);
                if (Hash(backup) != c.Before) throw new IOException("备份期间文件发生变化。");
            }
            if (c.After != null && Hash(inputs[c.Path]) != c.After) throw new InvalidDataException("暂存文件校验失败。");
        }
        Write(At(folder, "recovery.json"), undo);
        ct.ThrowIfCancellationRequested();
        Write(Pending(game), undo);
        try
        {
            foreach (var c in undo.Changes)
            {
                ct.ThrowIfCancellationRequested();
                VerifyChange(game, c, mounted);
                var target = At(game, c.Path);
                if (c.After == null) File.Delete(target);
                else
                {
                    Copy(inputs[c.Path], target, overwrite: c.Before != null);
                    if (Hash(target) != c.After) throw new IOException("写入校验失败：" + c.Path);
                }
            }
            ct.ThrowIfCancellationRequested();
            Write(Book(game), ledger);
            var updated = await instances.SetPackAsync(i.Id, meta, ct);
            File.Delete(Pending(game));
            return updated;
        }
        catch
        {
            await RestoreInterrupted(i, undo);
            throw;
        }
    }

    private async Task RestoreInterrupted(EraInstance i, Recovery recovery)
    {
        var game = i.GameDir;
        var folder = Backup(game, recovery.Backup.Id);
        foreach (var c in recovery.Changes.Reverse())
        {
            var p = Relative(c.Path);
            if (Protected(p) || Personal(p) && !c.Seed) throw new InvalidDataException("备份路径无效。");
            var target = At(game, p);
            var current = Existing(target);
            if (current == c.Before) continue;
            if (current != c.After) throw new IOException("恢复时检测到用户修改，保留备份：" + p);
            if (c.Before == null) File.Delete(target);
            else
            {
                var backup = At(folder, "files/" + p);
                if (Hash(backup) != c.Before) throw new IOException("备份校验失败：" + p);
                Copy(backup, target);
            }
        }
        if (recovery.OldLedger == null) File.Delete(Book(game)); else Write(Book(game), recovery.OldLedger);
        await instances.SetPackAsync(i.Id, recovery.Previous, CancellationToken.None);
        File.Delete(Pending(game));
    }

    private static IEnumerable<Recovery> History(string game, Ledger? ledger)
    {
        var visited = new HashSet<string>(Names);
        while (ledger?.BackupId is { } id)
        {
            if (!visited.Add(id)) throw new InvalidDataException("备份链循环。");
            var item = Read<Recovery>(At(Backup(game, id), "recovery.json"));
            if (item?.Backup.Id != id || item.OldLedger == null || item.OldLedger.PackId != ledger.PackId ||
                item.Backup.TargetVersion != ledger.Version) throw new InvalidDataException("备份链不完整。");
            yield return item;
            ledger = item.OldLedger;
        }
    }

    public Task<PackBackup[]> ListBackups(string instanceId, CancellationToken ct = default) => Locked(instanceId, async () =>
    {
        var game = (await Get(instanceId, ct)).GameDir;
        return History(game, Read<Ledger>(Book(game))).Select(x => x.Backup).ToArray();
    }, ct);

    public Task<EraInstance> RollbackAsync(string instanceId, string backupId, CancellationToken ct = default) => Locked(instanceId, async () =>
    {
        var i = await Get(instanceId, ct);
        var game = i.GameDir;
        var ledger = Read<Ledger>(Book(game)) ?? throw new IOException("没有受管账本。");
        var inputs = new Dictionary<string,string>(Names);
        var changes = new Dictionary<string,Change>(Names);
        foreach (var entry in History(game, ledger))
        {
            foreach (var c in entry.Changes.Where(c => !c.Seed))
            {
                var path = Relative(c.Path);
                if (changes.TryGetValue(path, out var recent) && recent.After != c.After)
                    throw new IOException("回滚存在文件冲突：" + path);
                changes[path] = new(path, recent == null ? c.After : recent.Before, c.Before);
                if (c.Before != null) inputs[path] = At(Backup(game, entry.Backup.Id), "files/" + path);
            }
            if (entry.Backup.Id != backupId) continue;
            var undo = new Recovery(new(Stamp("rollback"), i.PackVersion, entry.Previous.Version!, DateTimeOffset.UtcNow),
                PackMetadata.From(i), ledger, changes.Values.ToArray());
            return await Commit(i, undo, entry.Previous with { Source = i.UpdateManifestUrl }, entry.OldLedger!, inputs, ct);
        }
        throw new KeyNotFoundException("未找到所选备份。");
    }, ct);
}
