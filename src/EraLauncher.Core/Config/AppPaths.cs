namespace EraLauncher.Core.Config;

public sealed class AppPaths
{
    public string BaseDir { get; }
    public string DataRoot { get; }
    public string RuntimeDir { get; }
    public string WebDir { get; }
    public bool IsPortable { get; }

    public string ConfigFile => Path.Combine(DataRoot, "config.json");
    public string AccountsFile => Path.Combine(DataRoot, "accounts.dpapi.json");
    public string CacheDir => Path.Combine(DataRoot, "cache");
    public string StoreDir => Path.Combine(DataRoot, "store");
    public string JavaDir => Path.Combine(DataRoot, "java");
    public string InstancesDir => Path.Combine(DataRoot, "instances");
    public string SkinsDir => Path.Combine(DataRoot, "skins");
    public string VaultDir => Path.Combine(DataRoot, "vault");
    public string HashCacheDb => Path.Combine(CacheDir, "hash_lookup.sqlite");
    public string NewsCacheFile => Path.Combine(CacheDir, "news_cache.json");

    private AppPaths(string baseDir, string dataRoot, bool isPortable)
    {
        BaseDir = baseDir;
        DataRoot = dataRoot;
        RuntimeDir = Path.Combine(baseDir, "runtime");
        WebDir = Path.Combine(baseDir, "web");
        IsPortable = isPortable;
    }

    public static AppPaths Resolve(
        string? baseDir = null,
        string? localAppDataDir = null,
        bool? isProtectedInstallDir = null,
        string? customDataDir = null)
    {
        var resolvedBase = Path.GetFullPath(baseDir ?? AppContext.BaseDirectory);
        var resolvedLocal = localAppDataDir ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var portableFlagPath = Path.Combine(resolvedBase, "portable.flag");
        var hasPortableFlag = File.Exists(portableFlagPath);

        var isProtected = isProtectedInstallDir ?? IsUnderProtectedProgramFiles(resolvedBase);
        var isPortable = hasPortableFlag || !isProtected;

        string dataRoot;
        if (!string.IsNullOrWhiteSpace(customDataDir))
        {
            dataRoot = Path.GetFullPath(customDataDir);
        }
        else if (isPortable)
        {
            dataRoot = Path.Combine(resolvedBase, "data");
        }
        else
        {
            dataRoot = Path.Combine(resolvedLocal, "EraLauncher", "data");
        }

        return new AppPaths(resolvedBase, dataRoot, isPortable);
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(CacheDir);
        Directory.CreateDirectory(StoreDir);
        Directory.CreateDirectory(JavaDir);
        Directory.CreateDirectory(InstancesDir);
        Directory.CreateDirectory(SkinsDir);
        Directory.CreateDirectory(VaultDir);
    }

    private static bool IsUnderProtectedProgramFiles(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        return IsSubPathOf(full, programFiles)
            || IsSubPathOf(full, programFilesX86)
            || IsSubPathOf(full, windowsDir);
    }

    private static bool IsSubPathOf(string candidate, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        var normRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return candidate.Equals(normRoot, StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith(normRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
