using System.Text.Json;

namespace EraLauncher.Core.Multiplayer;

internal static class TerracottaHandshake
{
    internal static async Task<int> WaitAsync(string portFile, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(12);
        try
        {
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (File.Exists(portFile))
                    {
                        using var doc = JsonDocument.Parse(LocalFiles.Read(portFile, 4096));
                        if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                            doc.RootElement.TryGetProperty("port", out var value) && value.ValueKind == JsonValueKind.Number &&
                            value.TryGetInt32(out var port) && port is > 0 and <= 65535) return port;
                    }
                }
                catch (Exception e) when (e is IOException or JsonException)
                { System.Diagnostics.Debug.WriteLine(e.Message); }
                await Task.Delay(150, ct);
            }
            return 0;
        }
        finally
        {
            try { File.Delete(portFile); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning(e.Message); }
        }
    }
}
