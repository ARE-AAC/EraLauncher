using System.Security.Cryptography;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Vault;

internal static class VaultFiles
{
    internal static string ResolveUniqueDestination(string dir, string fileName, string candidateFile)
    {
        var dest = PackIo.At(dir, fileName);
        if (!File.Exists(dest) || FilesMatch(dest, candidateFile)) return dest;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 2; i < 1000; i++)
        {
            var next = PackIo.At(dir, $"{stem}-{i}{ext}");
            if (!File.Exists(next) || FilesMatch(next, candidateFile)) return next;
        }
        return PackIo.At(dir, $"{stem}-{Guid.NewGuid():N}{ext}");
    }

    internal static bool FilesMatch(string a, string b)
    {
        var fa = new FileInfo(a);
        var fb = new FileInfo(b);
        if (fa.Length != fb.Length) return false;
        using var sa = File.OpenRead(a);
        using var sb = File.OpenRead(b);
        return SHA256.HashData(sa).SequenceEqual(SHA256.HashData(sb));
    }

}
