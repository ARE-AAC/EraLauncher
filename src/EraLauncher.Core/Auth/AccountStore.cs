using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Auth;

public sealed class AccountStore : IDisposable
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("EraLauncher.DPAPI.v1.Bohemia");

    private static readonly JsonSerializerOptions JsonOptions = EraJson.File;

    private sealed record ProtectedEnvelope
    {
        public int Version { get; init; } = 1;
        public required string ProtectedBase64 { get; init; }
    }

    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public AccountStore(AppPaths paths)
    {
        _paths = paths;
    }

    public async Task<IReadOnlyList<AccountRecord>> LoadAllAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            return await LoadAllUnlockedAsync(ct);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task UpsertAsync(AccountRecord account, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            var list = (await LoadAllUnlockedAsync(ct)).ToList();
            var idx = list.FindIndex(a => a.Id.Equals(account.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) list[idx] = account with { UpdatedUtc = DateTimeOffset.UtcNow };
            else list.Add(account with { UpdatedUtc = DateTimeOffset.UtcNow });

            await SaveAllUnlockedAsync(list, ct);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    // Do not resurrect an account removed while a remote skin was downloading.
    internal async Task<AccountRecord?> UpdateSkinAsync(string id, Func<AccountRecord, AccountRecord> update, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            var list = (await LoadAllUnlockedAsync(ct)).ToList();
            int i = list.FindIndex(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return null;
            list[i] = update(list[i]) with { UpdatedUtc = DateTimeOffset.UtcNow };
            await SaveAllUnlockedAsync(list, ct);
            return list[i];
        }
        finally { _ioLock.Release(); }
    }

    public async Task RemoveAsync(string accountId, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            var list = (await LoadAllUnlockedAsync(ct)).Where(a => !a.Id.Equals(accountId, StringComparison.OrdinalIgnoreCase)).ToList();
            await SaveAllUnlockedAsync(list, ct);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<IReadOnlyList<AccountRecord>> LoadAllUnlockedAsync(CancellationToken ct)
    {
        _paths.EnsureDirectories();
        if (!File.Exists(_paths.AccountsFile))
            return Array.Empty<AccountRecord>();

        try
        {
            var raw = await File.ReadAllTextAsync(_paths.AccountsFile, Encoding.UTF8, ct);
            var env = JsonSerializer.Deserialize<ProtectedEnvelope>(raw, JsonOptions);
            if (env is null || string.IsNullOrWhiteSpace(env.ProtectedBase64))
                return Array.Empty<AccountRecord>();

            var cipher = Convert.FromBase64String(env.ProtectedBase64);
            var plain = UnprotectBytes(cipher);
            var list = JsonSerializer.Deserialize<List<AccountRecord>>(plain, JsonOptions);
            return list ?? new List<AccountRecord>();
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException)
        {
            try { File.Copy(_paths.AccountsFile, _paths.AccountsFile + ".corrupt.bak", overwrite: true); } catch { }
            return Array.Empty<AccountRecord>();
        }
    }

    private async Task SaveAllUnlockedAsync(List<AccountRecord> accounts, CancellationToken ct)
    {
        _paths.EnsureDirectories();
        var plain = JsonSerializer.SerializeToUtf8Bytes(accounts, JsonOptions);
        var cipher = ProtectBytes(plain);
        var env = new ProtectedEnvelope { ProtectedBase64 = Convert.ToBase64String(cipher) };
        var json = JsonSerializer.Serialize(env, JsonOptions);

        var tmp = _paths.AccountsFile + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        await File.WriteAllTextAsync(tmp, json, Encoding.UTF8, ct);
        File.Move(tmp, _paths.AccountsFile, overwrite: true);
    }

    private static byte[] ProtectBytes(byte[] plain)
    {
        if (OperatingSystem.IsWindows())
            return ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        return plain;
    }

    private static byte[] UnprotectBytes(byte[] cipher)
    {
        if (OperatingSystem.IsWindows())
            return ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
        return cipher;
    }

    public void Dispose() => _ioLock.Dispose();
}
