using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace EraLauncher.Core.Localization;

public interface ILocalInference
{
    Task<string> CompleteAsync(string prompt, CancellationToken ct);
}

// Own exactly one child per job; do not attach to a pre-existing service or inherit a system proxy.
public sealed class LlamaSidecar(ModelStatus state) : ILocalInference, IDisposable
{
    private Process? _child;
    private readonly HttpClient _local = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromMinutes(4) };

    private async Task StartAsync(CancellationToken ct)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        _local.BaseAddress = new Uri($"http://127.0.0.1:{port}/");
        _local.DefaultRequestHeaders.Authorization = new("Bearer", secret);
        var info = new ProcessStartInfo(state.ServerPath) {
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(state.ServerPath)!,
            ArgumentList = { "-m", state.ModelPath, "--host", "127.0.0.1", "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--api-key", secret, "--no-webui", "--offline", "-c", "8192", "-np", "1" }
        };
        _child = Process.Start(info) ?? throw new IOException("无法启动离线推理引擎。");
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        startup.CancelAfter(TimeSpan.FromSeconds(120));
        while (!_child.HasExited)
        {
            await Task.Delay(300, startup.Token);
            try
            {
                using var res = await _local.GetAsync("health", startup.Token);
                if (res.IsSuccessStatusCode && !_child.HasExited) return;
            }
            catch (HttpRequestException) { }
        }
        throw new IOException("llama-server 启动失败，请检查 GGUF 和运行库。");
    }

    public async Task<string> CompleteAsync(string prompt, CancellationToken ct)
    {
        if (_child == null) await StartAsync(ct);
        if (_child!.HasExited) throw new IOException("离线推理引擎已退出。");
        using var res = await _local.PostAsJsonAsync("v1/chat/completions", new {
            messages = new[] { new { role = "user", content = prompt } },
            temperature = 0.1, max_tokens = 4096, response_format = new { type = "json_object" }
        }, ct);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    internal void Stop()
    {
        if (_child == null) return;
        try { if (!_child.HasExited) _child.Kill(); }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        _local.Dispose();
        Stop();
        _child?.Dispose();
    }
}
