using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EraLauncher.Core.Auth;

namespace EraLauncher.Core.Launch;

/// <summary>
/// Ephemeral loopback Yggdrasil server paired with authlib-injector so Offline accounts
/// display their launcher-configured custom skins and slim/classic arm models inside Minecraft.
/// </summary>
internal sealed class LocalSkinServer : IDisposable
{
    private static readonly string[] SkinDomains = ["127.0.0.1", "localhost"];
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly RSA _rsa;
    private readonly string _username;
    private readonly string _accountUuid;
    private readonly string _offlineUuid;
    private readonly string _skinModel;
    private readonly byte[] _skinBytes;
    private readonly string _skinHash;
    private readonly string _metadataJson;
    private readonly byte[] _metadataBytes;
    private int _disposed;

    public int Port { get; }
    public string BaseUrl => $"http://127.0.0.1:{Port}";
    public string PrefetchedMetadataBase64 { get; }

    private LocalSkinServer(string username, string accountUuid, string skinModel, byte[] skinBytes)
    {
        _username = username;
        _accountUuid = NormalizeUuid(accountUuid);
        _offlineUuid = ComputeOfflinePlayerUuid(username);
        _skinModel = string.Equals(skinModel, "slim", StringComparison.OrdinalIgnoreCase) ? "slim" : "classic";
        _skinBytes = skinBytes;
        _skinHash = Convert.ToHexString(SHA256.HashData(skinBytes)).ToLowerInvariant();
        _rsa = RSA.Create(2048);

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        _metadataJson = JsonSerializer.Serialize(new
        {
            meta = new Dictionary<string, object>
            {
                ["serverName"] = "StarEra Local Skin",
                ["implementationName"] = "era-local-yggdrasil",
                ["implementationVersion"] = "1.0.0",
                ["feature.non_email_login"] = true
            },
            skinDomains = SkinDomains,
            signaturePublickey = _rsa.ExportSubjectPublicKeyInfoPem()
        });
        _metadataBytes = Encoding.UTF8.GetBytes(_metadataJson);
        PrefetchedMetadataBase64 = Convert.ToBase64String(_metadataBytes);

        _ = Task.Run(AcceptLoopAsync);
    }

    internal static LocalSkinServer? TryStart(AccountRecord account)
    {
        if (account.Type != AccountType.Offline || string.IsNullOrWhiteSpace(account.SkinPath))
        {
            return null;
        }

        if (!File.Exists(account.SkinPath))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(account.SkinPath);
        if (bytes.Length == 0 || bytes.Length > 2 * 1024 * 1024)
        {
            return null;
        }

        return new LocalSkinServer(account.Username, account.Uuid, account.SkinModel, bytes);
    }

    internal static string NormalizeUuid(string raw)
        => (raw ?? string.Empty).Replace("-", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant();

    [SuppressMessage("Security", "CA5351", Justification = "Minecraft offline player UUIDv3 protocol mandates MD5 over 'OfflinePlayer:<username>'.")]
    internal static string ComputeOfflinePlayerUuid(string username)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + username));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                _ = HandleClientAsync(client);
            }
            catch (OperationCanceledException)
            {
                client?.Dispose();
                break;
            }
            catch
            {
                client?.Dispose();
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                using var stream = client.GetStream();
                var request = await ReadHttpRequestAsync(stream).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var (status, contentType, body) = Route(request.Value.Method, request.Value.Target, request.Value.Body);
                await WriteHttpResponseAsync(stream, status, contentType, body).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private (string Status, string ContentType, byte[] Body) Route(string method, string target, string body)
    {
        var qIdx = target.IndexOf('?', StringComparison.Ordinal);
        var path = qIdx >= 0 ? target[..qIdx] : target;
        var query = qIdx >= 0 ? target[(qIdx + 1)..] : string.Empty;

        if (method == "GET" && (path == "/" || path.Length == 0))
        {
            return ("200 OK", "application/json; charset=utf-8", _metadataBytes);
        }

        if (method == "GET" && path.Equals($"/textures/{_skinHash}.png", StringComparison.OrdinalIgnoreCase))
        {
            return ("200 OK", "image/png", _skinBytes);
        }

        const string profilePrefix = "/sessionserver/session/minecraft/profile/";
        if (method == "GET" && path.StartsWith(profilePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var reqUuid = NormalizeUuid(path[profilePrefix.Length..]);
            if (reqUuid == _accountUuid || reqUuid == _offlineUuid)
            {
                return ("200 OK", "application/json; charset=utf-8", BuildSignedProfileJson(reqUuid));
            }

            return ("204 No Content", "application/json; charset=utf-8", Array.Empty<byte>());
        }

        if (method == "GET" && path.Equals("/sessionserver/session/minecraft/hasJoined", StringComparison.OrdinalIgnoreCase))
        {
            if (QueryMatchesUsername(query))
            {
                return ("200 OK", "application/json; charset=utf-8", BuildSignedProfileJson(_accountUuid));
            }

            return ("204 No Content", "application/json; charset=utf-8", Array.Empty<byte>());
        }

        if (method == "POST" && path.Equals("/api/profiles/minecraft", StringComparison.OrdinalIgnoreCase))
        {
            return ("200 OK", "application/json; charset=utf-8", BuildProfilesLookupJson(body));
        }

        return ("404 Not Found", "application/json; charset=utf-8", Array.Empty<byte>());
    }

    private bool QueryMatchesUsername(string query)
    {
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            if (pair[..eq].Equals("username", StringComparison.OrdinalIgnoreCase))
            {
                var value = Uri.UnescapeDataString(pair[(eq + 1)..]);
                return value.Equals(_username, StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private byte[] BuildProfilesLookupJson(string body)
    {
        try
        {
            var names = JsonSerializer.Deserialize<List<string>>(body);
            if (names is not null && names.Any(n => string.Equals(n, _username, StringComparison.OrdinalIgnoreCase)))
            {
                return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[]
                {
                    new { id = _accountUuid, name = _username }
                }));
            }
        }
        catch
        {
        }

        return Encoding.UTF8.GetBytes("[]");
    }

    [SuppressMessage("Security", "CA5350", Justification = "Mojang Yggdrasil authlib Property.isSignatureValid mandates SHA1withRSA.")]
    private byte[] BuildSignedProfileJson(string profileUuid)
    {
        var skinEntry = new Dictionary<string, object>
        {
            ["url"] = $"{BaseUrl}/textures/{_skinHash}.png"
        };
        if (_skinModel == "slim")
        {
            skinEntry["metadata"] = new Dictionary<string, string> { ["model"] = "slim" };
        }

        var texturesPayload = new Dictionary<string, object>
        {
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["profileId"] = profileUuid,
            ["profileName"] = _username,
            ["textures"] = new Dictionary<string, object> { ["SKIN"] = skinEntry }
        };

        var valueBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(texturesPayload)));
        var signature = Convert.ToBase64String(
            _rsa.SignData(Encoding.UTF8.GetBytes(valueBase64), HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1));

        var profile = new
        {
            id = profileUuid,
            name = _username,
            properties = new[]
            {
                new
                {
                    name = "textures",
                    value = valueBase64,
                    signature
                }
            }
        };
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(profile));
    }

    private static async Task<(string Method, string Target, string Body)?> ReadHttpRequestAsync(NetworkStream stream)
    {
        var buffer = new byte[8192];
        var total = 0;
        var headerEnd = -1;

        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total)).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            total += read;
            headerEnd = FindHeaderEnd(buffer, total);
            if (headerEnd >= 0)
            {
                break;
            }
        }

        if (headerEnd < 0)
        {
            return null;
        }

        var headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0)
        {
            return null;
        }

        var parts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return null;
        }

        var contentLength = 0;
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(lines[i]["Content-Length:".Length..].Trim(), out var len) &&
                len > 0)
            {
                contentLength = Math.Min(len, 65536);
            }
        }

        var bodyStart = headerEnd + 4;
        var bodyBytes = new byte[contentLength];
        var copied = Math.Min(contentLength, Math.Max(0, total - bodyStart));
        if (copied > 0)
        {
            Buffer.BlockCopy(buffer, bodyStart, bodyBytes, 0, copied);
        }

        while (copied < contentLength)
        {
            var read = await stream.ReadAsync(bodyBytes.AsMemory(copied, contentLength - copied)).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            copied += read;
        }

        return (parts[0].ToUpperInvariant(), parts[1], Encoding.UTF8.GetString(bodyBytes, 0, copied));
    }

    private static int FindHeaderEnd(byte[] data, int length)
    {
        for (var i = 0; i <= length - 4; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task WriteHttpResponseAsync(NetworkStream stream, string status, string contentType, byte[] body)
    {
        var headers =
            $"HTTP/1.1 {status}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "X-Authlib-Injector-API-Location: /\r\n" +
            "Connection: close\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(headers);
        await stream.WriteAsync(headerBytes).ConfigureAwait(false);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body).ConfigureAwait(false);
        }

        await stream.FlushAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        try { _rsa.Dispose(); } catch { }
        try { _cts.Dispose(); } catch { }
    }
}
