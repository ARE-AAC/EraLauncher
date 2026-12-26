using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Auth;

public sealed class AccountStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("EraLauncher.DPAPI.v1.Bohemia");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private sealed record ProtectedEnvelope
    {
        public int Version { get; init; } = 1;
        public required string ProtectedBase64 { get; init; }
    }

    private readonly AppPaths _paths;

    public AccountStore(AppPaths paths)
    {
        _paths = paths;
    }

    public async Task<IReadOnlyList<AccountRecord>> LoadAllAsync(CancellationToken ct = default)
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
        catch
        {
            return Array.Empty<AccountRecord>();
        }
    }

    public async Task UpsertAsync(AccountRecord account, CancellationToken ct = default)
    {
        var list = (await LoadAllAsync(ct)).ToList();
        var idx = list.FindIndex(a => a.Id.Equals(account.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) list[idx] = account with { UpdatedUtc = DateTimeOffset.UtcNow };
        else list.Add(account with { UpdatedUtc = DateTimeOffset.UtcNow });

        await SaveAllAsync(list, ct);
    }

    public async Task RemoveAsync(string accountId, CancellationToken ct = default)
    {
        var list = (await LoadAllAsync(ct)).Where(a => !a.Id.Equals(accountId, StringComparison.OrdinalIgnoreCase)).ToList();
        await SaveAllAsync(list, ct);
    }

    private async Task SaveAllAsync(List<AccountRecord> accounts, CancellationToken ct)
    {
        _paths.EnsureDirectories();
        var plain = JsonSerializer.SerializeToUtf8Bytes(accounts, JsonOptions);
        var cipher = ProtectBytes(plain);
        var env = new ProtectedEnvelope { ProtectedBase64 = Convert.ToBase64String(cipher) };
        var json = JsonSerializer.Serialize(env, JsonOptions);

        var tmp = _paths.AccountsFile + ".tmp";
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
}
