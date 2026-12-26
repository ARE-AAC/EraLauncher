using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EraLauncher.Core.Config;
using EraLauncher.Core.Dlc;
using EraLauncher.Core.Instances;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Tests.M4;

public abstract class PackFixture : IDisposable
{
    protected sealed class MemoryHttp : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Data = new();
        public readonly List<string> Calls = [];
        public Action<string>? Trigger;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Calls.Add(url);
            Trigger?.Invoke(url);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Data.TryGetValue(url, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
    protected const string Url = "https://fixtures.test/pack-manifest.json";
    protected const string Catalog = "https://fixtures.test/dlc-catalog.json";
    protected readonly string Root = Path.Combine(Path.GetTempPath(), "era-m4-" + Guid.NewGuid().ToString("N"));
    protected readonly AppPaths Paths;
    protected readonly InstanceManager Instances;
    protected readonly ConfigStore Config;
    protected readonly MemoryHttp Mock = new();
    protected readonly HttpClient Client;
    protected readonly ModpackUpdateService Packs;
    protected readonly DlcManagerService Dlc;
    protected readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected PackFixture()
    {
        Paths = AppPaths.Resolve(Root);
        Paths.EnsureDirectories();
        Instances = new(Paths);
        Config = new(Paths);
        Client = new(Mock);
        Packs = new(Paths, Config, Instances, Client);
        Dlc = new(Paths, Config, Instances, Client);
    }

    protected static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    protected void Send(string url, object data) => Mock.Data[url] = JsonSerializer.SerializeToUtf8Bytes(data, Json);
    protected PackFile FileSpec(string path, string data, string mode = "managed")
    {
        var bytes = Encoding.UTF8.GetBytes(data);
        var uri = "https://fixtures.test/" + Sha(bytes);
        Mock.Data[uri] = bytes;
        return new(path, Sha(bytes), bytes.Length, uri, mode);
    }
    protected PackManifest Publish(string version, params PackFile[] files)
    {
        var m = new PackManifest(1, "sample", "Demo", version, "1.20.1", ModLoaderType.Fabric, "0.15.0",
            DateTimeOffset.UnixEpoch, "test", "0.5.0", Catalog, files);
        Send(Url, m);
        return m;
    }
    protected async Task<EraInstance> Install(params PackFile[] files)
    {
        Publish("1.0", files);
        return await Packs.InstallFromManifestAsync(Url);
    }
    protected static string PathIn(EraInstance inst, string path) => Path.Combine(inst.GameDir, path);
    protected static string Read(EraInstance inst, string path) => File.ReadAllText(PathIn(inst, path));
    protected static void Put(string root, string relative, string data)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, data);
    }
    protected async Task<EraInstance> Apply(EraInstance i) => await Packs.ApplyAsync(i.Id, (await Packs.CheckAsync(i.Id)).Fingerprint);

    protected DlcItem Addon(string id = "addon", int tier = 1, params string[] paths)
    {
        if (paths.Length == 0) paths = ["mods/" + id + ".jar"];
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
            foreach (var p in paths)
            {
                using var writer = new StreamWriter(zip.CreateEntry(p).Open());
                writer.Write("payload:" + id);
            }
        var bytes = memory.ToArray();
        var url = "https://fixtures.test/" + id + ".zip";
        Mock.Data[url] = bytes;
        return new(id, id, "1.0", tier, "summary", bytes.Length, url, Sha(bytes));
    }
    protected Task<DlcOverview> Sync(EraInstance i, params DlcItem[] items)
    {
        Send(Catalog, new DlcCatalog(1, "sample", items));
        return Dlc.SyncCatalogAsync(i.Id);
    }
    public void Dispose()
    {
        GC.SuppressFinalize(this);
        Client.Dispose();
        Directory.Delete(Root, true);
    }
}
