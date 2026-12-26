using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Tests.M3;

public abstract class Fixture : IDisposable
{
    protected readonly string Game = Path.Combine(Path.GetTempPath(), "Era_M3_" + Guid.NewGuid().ToString("N"));
    protected readonly AppPaths Paths;
    protected readonly EraInstance Instance;
    protected Fixture()
    {
        Paths = AppPaths.Resolve(Game);
        Paths.EnsureDirectories();
        Directory.CreateDirectory(Path.Combine(Game, "mods"));
        Directory.CreateDirectory(Path.Combine(Game, "shaderpacks"));
        Instance = new EraInstance { Id = "test", Name = "fixture", MinecraftRootDir = Game, GameDir = Game, McVersion = "1.20.1" };
    }

    protected static void Archive(string path, params (string Path, string Body)[] entries)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
            foreach (var (key, text) in entries)
            {
                using var file = zip.CreateEntry(key).Open();
                file.Write(Encoding.UTF8.GetBytes(text));
            }
        File.WriteAllBytes(path, bytes.ToArray());
    }

    protected string Shader => Path.Combine(Game, "shaderpacks", "Demo.zip");
    protected string Jar => Path.Combine(Game, "mods", "demo.jar");
    protected static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
    protected static string Entry(string zipPath, string key)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        using var reader = new StreamReader(zip.GetEntry(key)!.Open());
        return reader.ReadToEnd();
    }

    public void Dispose() { Directory.Delete(Game, true); GC.SuppressFinalize(this); }
}
