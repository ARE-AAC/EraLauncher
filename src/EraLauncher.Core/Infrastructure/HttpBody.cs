using System.Text;

namespace EraLauncher.Core.Infrastructure;

internal static class HttpBody
{
    // Call with ResponseHeadersRead: enforce both declared and actual bytes.
    internal static async Task<string> TextAsync(HttpContent content, int limit, CancellationToken ct)
    {
        if (content.Headers.ContentLength > limit) throw new IOException("Response too large.");
        await using var source = await content.ReadAsStreamAsync(ct);
        using var bytes = new MemoryStream();
        var buffer = new byte[16384];
        while (true)
        {
            var n = await source.ReadAsync(buffer, ct);
            if (n == 0) break;
            if (bytes.Length + n > limit) throw new IOException("Response too large.");
            bytes.Write(buffer, 0, n);
        }
        bytes.Position = 0;
        using var reader = new StreamReader(bytes, Encoding.UTF8, true);
        return await reader.ReadToEndAsync(ct);
    }
}
