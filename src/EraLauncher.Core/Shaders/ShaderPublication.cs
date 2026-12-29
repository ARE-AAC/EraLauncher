using EraLauncher.Core.Config;
using EraLauncher.Core.Localization;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Shaders;

internal sealed record ShaderReceipt(string Name, string SourceHash, string OutputHash, string? OriginalSettings, int LanguageKeys);

// The private receipt, never a suffix alone, authorizes replacing/deleting a generated ZIP.
internal sealed class ShaderPublication
{
    private readonly TranslationTarget _target;
    private readonly string _game;
    private readonly string _name;
    private readonly string _source;
    private readonly string _receipt;
    private readonly string _output;
    private readonly string _originalSettings;
    private readonly string _translatedSettings;
    private readonly ShaderReceipt? _state;

    internal string Name => Path.GetFileName(_output);
    internal int LanguageKeys => _state?.LanguageKeys ?? 0;
    internal bool HasReceipt => _state != null;
    internal bool Owned => _state != null && File.Exists(_output);
    internal static bool Reserved(string name) => TranslationTarget.IsReservedShaderSuffix(name);

    internal ShaderPublication(AppPaths paths, string game, string name, TranslationTarget? target = null)
    {
        _target = target ?? TranslationTarget.ZhCn;
        _game = game;
        _name = name;
        _source = ShaderPackParser.Resolve(game, name);
        var stem = File.Exists(_source) ? Path.GetFileNameWithoutExtension(name) : name;
        _output = PackIo.At(game, "shaderpacks/" + PackIo.Segment(stem + _target.ShaderSuffix));
        _originalSettings = PackIo.At(game, "shaderpacks/" + name + ".txt");
        _translatedSettings = PackIo.At(game, "shaderpacks/" + Name + ".txt");
        var receiptKeySource = _target.Code == "zh_cn"
            ? Path.GetFullPath(_source).ToUpperInvariant()
            : Path.GetFullPath(_source).ToUpperInvariant() + "|" + _target.Code;
        var key = LocalFiles.Hash(receiptKeySource);
        _receipt = PackIo.At(paths.DataRoot, "shader-sync/" + key + ".json");
        _state = PackIo.Read<ShaderReceipt>(_receipt);
    }

    internal bool Matches(ShaderPack pack) => Owned && _state!.SourceHash == pack.Hash &&
        PackIo.Names.Equals(_state.Name, _name) && PackIo.Hash(_output) == _state.OutputHash;

    private void CheckOwner()
    {
        if (Reserved(_name)) throw new InvalidDataException("请从原光影包操作，而非再次派生汉化副本。");
        if (Directory.Exists(_output) || Directory.Exists(_translatedSettings) || Directory.Exists(_originalSettings))
            throw new InvalidDataException("光影目标与已有目录重名。");
        if (_state == null)
        {
            if (File.Exists(_output) || File.Exists(_translatedSettings))
                throw new InvalidDataException("存在同名个人光影或设置文件，未覆盖。");
        }
        else if (!PackIo.Names.Equals(_state.Name, _name) ||
            (File.Exists(_output) && PackIo.Hash(_output) != _state.OutputHash))
            throw new InvalidDataException("汉化副本已被外部修改，已停止写入。请先备份并移走该文件。");
    }

    internal static void CheckPending(string game)
    {
        if (File.Exists(PackIo.At(game, ".era-pack/pending.json")))
            throw new InvalidDataException("请先完成整合包恢复。");
    }

    internal static void CheckLedger(string game, params string[] destinations)
    {
        var ledger = PackIo.Read<Ledger>(PackIo.At(game, ".era-pack/ledger.json"));
        CheckPending(game);
        if (ledger == null) return;
        if (ledger.Managed == null) throw new InvalidDataException("整合包账本缺少 managed。");
        foreach (var key in ledger.Managed.Keys)
        {
            var file = PackIo.Relative(key);
            foreach (var target in destinations)
                if (PackIo.Names.Equals(file, target) || file.StartsWith(target + "/", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("目标受整合包管理，已保留原文件：" + target);
        }
    }

    private void Guard()
    {
        CheckOwner();
        CheckLedger(_game, "shaderpacks/" + Name, "shaderpacks/" + Name + ".txt");
    }

    // If only the original changed since the initial fork, carry it forward.
    // If both branches changed, never guess which settings the player wants.
    private bool PullSettings()
    {
        if (_state == null || (!File.Exists(_output) && !File.Exists(_translatedSettings))) return true;
        var current = PackIo.Existing(_originalSettings);
        if (current == _state.OriginalSettings) return false;
        var translated = PackIo.Existing(_translatedSettings);
        if (translated != _state.OriginalSettings && translated != current)
            throw new IOException("原版与汉化版参数均有外部改动，请先合并两个 .txt 文件。");
        return true;
    }

    private static void CopySettings(string from, string to)
    {
        if (File.Exists(from))
        {
            if (new FileInfo(from).Length > 4 << 20) throw new InvalidDataException("光影设置文件过大。");
            PackIo.Copy(from, to);
        }
        else File.Delete(to);
    }

    private void SaveReceipt(string hash, int keys) => PackIo.Write(_receipt,
        new ShaderReceipt(_name, hash, PackIo.Hash(_output), PackIo.Existing(_originalSettings), keys));

    internal void Publish(ShaderPack pack, Dictionary<string, string> labels, bool activate)
    {
        Guard();
        if (Directory.Exists(_source)) CheckLedger(_game, "shaderpacks/" + _name);
        if (pack.Invalid) throw new InvalidDataException(pack.Warning);
        var merged = _target.Code == "zh_cn"
            ? new Dictionary<string, string>(pack.Native)
            : (_target.Code == "en_us" ? new Dictionary<string, string>(pack.English) : new Dictionary<string, string>());
        foreach (var (k, v) in labels) merged[k] = v;
        if (labels.Count == 0) throw new InvalidDataException("没有可安全同步的新译文。");
        var pull = PullSettings();
        ShaderMutation.Apply([_output, _translatedSettings, _receipt], () =>
        {
            LocalFiles.Replace(_output, stream =>
            {
                ShaderArchive.Write(_source, stream, merged, _target.Code);
                if ((File.Exists(_source) ? PackIo.Hash(_source) : ShaderArchive.DirectoryHash(_source)) != pack.Hash)
                    throw new IOException("生成期间原光影已经更新，请重新读取。");
            }, overwrite: _state != null);
            var check = new ShaderPackParser().Parse(_game, Name);
            if (check.Invalid)
                throw new InvalidDataException("派生光影的语言文件复检失败。");
            if (_target.Code == "zh_cn" && (check.Native.Count != merged.Count ||
                merged.Any(kv => check.Native.GetValueOrDefault(kv.Key) != kv.Value)))
                throw new InvalidDataException("派生光影的语言文件复检失败。");
            if (pull) CopySettings(_originalSettings, _translatedSettings);
            SaveReceipt(pack.Hash, _target.Code == "zh_cn" ? check.Native.Count : merged.Count);
            if (activate) ShaderConfigService.SetActive(_game, Name);
        });
    }

    internal void Activate()
    {
        Guard();
        var pull = PullSettings();
        ShaderMutation.Apply([_translatedSettings, _receipt], () =>
        {
            if (pull)
            {
                CopySettings(_originalSettings, _translatedSettings);
                SaveReceipt(_state!.SourceHash, LanguageKeys);
            }
            ShaderConfigService.SetActive(_game, Name);
        });
    }

    internal void Restore()
    {
        var configured = ShaderConfigService.Selected(_game);
        bool selected = PackIo.Names.Equals(configured, Name);
        Guard();
        if (_state == null) return;
        bool push = !PullSettings() && PackIo.Existing(_translatedSettings) != _state.OriginalSettings;
        var targets = new List<string> { _translatedSettings, _output, _receipt };
        if (push) targets.Add(_originalSettings);
        ShaderMutation.Apply(targets, () =>
        {
            if (push) CopySettings(_translatedSettings, _originalSettings);
            File.Delete(_translatedSettings);
            File.Delete(_output);
            File.Delete(_receipt);
            if (selected) ShaderConfigService.SelectOnly(_game, _name);
        });
    }
}
