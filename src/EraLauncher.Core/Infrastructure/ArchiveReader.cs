using System.IO.Compression;
using System.Text;

namespace EraLauncher.Core.Infrastructure;

internal static class ArchiveReader
{
    static ArchiveReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    internal static ZipArchive Open(string path)
    {
        var archive = ZipFile.OpenRead(path);
        try
        {
            if (!archive.Entries.Any(e => e.FullName.Contains('\uFFFD'))) return archive;
        }
        catch
        {
            archive.Dispose();
            throw;
        }
        archive.Dispose();
        return ZipFile.Open(path, ZipArchiveMode.Read, Encoding.GetEncoding("GB18030"));
    }
}
