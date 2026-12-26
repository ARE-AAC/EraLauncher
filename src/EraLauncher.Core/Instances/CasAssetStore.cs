using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace EraLauncher.Core.Instances;

public enum MaterializeMode
{
    HardLinked,
    CopiedFallback
}

public sealed class CasAssetStore
{
    private readonly string _objectsRoot;
    private readonly Func<string, string, bool> _hardLinkInvoker;

    public CasAssetStore(string storeRoot, Func<string, string, bool>? hardLinkInvoker = null)
    {
        _objectsRoot = Path.Combine(storeRoot, "objects");
        _hardLinkInvoker = hardLinkInvoker ?? CreateHardLinkNative;
    }

    public string GetObjectPath(string sha1)
    {
        var norm = (sha1 ?? string.Empty).Trim().ToLowerInvariant();
        if (norm.Length != 40 || !norm.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
            throw new ArgumentException("Invalid SHA-1 hash: expected 40 lowercase hex characters.", nameof(sha1));

        var rootFull = Path.GetFullPath(_objectsRoot);
        if (!rootFull.EndsWith(Path.DirectorySeparatorChar)) rootFull += Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(rootFull, norm[..2], norm));
        if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Resolved CAS path escapes objects root.", nameof(sha1));

        return candidate;
    }

    public async Task<string> PutFileAsync(string sourcePath, CancellationToken ct = default)
    {
        var sha1 = await ComputeSha1Async(sourcePath, ct);
        var objPath = GetObjectPath(sha1);
        Directory.CreateDirectory(Path.GetDirectoryName(objPath)!);

        if (!File.Exists(objPath))
        {
            var tmp = objPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.Copy(sourcePath, tmp, overwrite: true);
            try
            {
                File.Move(tmp, objPath, overwrite: false);
            }
            catch (IOException)
            {
                if (File.Exists(tmp)) File.Delete(tmp);
                if (!File.Exists(objPath)) throw;
            }
        }

        return sha1;
    }

    public async Task<string> PutBytesAsync(byte[] data, CancellationToken ct = default)
    {
#pragma warning disable CA5350 // Existing Mojang/Modrinth checksum or cache identifier; not a trust boundary
        var sha1 = Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant();
#pragma warning restore CA5350
        var objPath = GetObjectPath(sha1);
        Directory.CreateDirectory(Path.GetDirectoryName(objPath)!);

        if (!File.Exists(objPath))
        {
            var tmp = objPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(tmp, data, ct);
            try
            {
                File.Move(tmp, objPath, overwrite: false);
            }
            catch (IOException)
            {
                if (File.Exists(tmp)) File.Delete(tmp);
                if (!File.Exists(objPath)) throw;
            }
        }

        return sha1;
    }

    public Task<MaterializeMode> MaterializeAsync(string sha1, string targetPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var objPath = GetObjectPath(sha1);
        if (!File.Exists(objPath))
            throw new FileNotFoundException($"CAS object not found: {sha1}", objPath);

        var parent = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(parent))
            Directory.CreateDirectory(parent);

        if (File.Exists(targetPath))
            File.Delete(targetPath);

        try
        {
            if (_hardLinkInvoker(targetPath, objPath))
            {
                return Task.FromResult(MaterializeMode.HardLinked);
            }
        }
        catch
        {
            // Fallback cleanly to copy on cross-device or non-NTFS volumes.
        }

        File.Copy(objPath, targetPath, overwrite: true);
        return Task.FromResult(MaterializeMode.CopiedFallback);
    }

    public static async Task<string> ComputeSha1Async(string filePath, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(filePath);
#pragma warning disable CA5350 // Existing Mojang/Modrinth checksum or cache identifier; not a trust boundary
        var hash = await SHA1.HashDataAsync(stream, ct);
#pragma warning restore CA5350
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static bool CreateHardLinkNative(string newLinkPath, string existingFilePath)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        return CreateHardLinkW(newLinkPath, existingFilePath, IntPtr.Zero);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);
}
