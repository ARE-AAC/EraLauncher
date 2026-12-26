using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EraLauncher.Core.Config;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.PackUpdates;

Console.OutputEncoding = new UTF8Encoding(false);
if (args.Length != 2 || args[0] is not ("pack" or "dlc"))
{
    Console.Error.WriteLine("era-pack <pack|dlc> request.json");
    return 2;
}
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
try
{
    var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    var options = JsonSerializer.Deserialize<PublishRequest>(await File.ReadAllTextAsync(args[1], cancel.Token), json)
        ?? throw new InvalidDataException("参数无效。");
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    var service = new PackPublisherService(new ModHashLookupClient(AppPaths.Resolve(), http));
    var report = args[0] == "dlc" ? service.BuildDlc(options, ct: cancel.Token)
        : await service.BuildManifestAsync(options, ct: cancel.Token);
    Console.WriteLine(JsonSerializer.Serialize(report, json));
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
