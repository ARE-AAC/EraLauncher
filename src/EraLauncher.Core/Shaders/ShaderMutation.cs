using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Shaders;

internal static class ShaderMutation
{
    // Small write set, same-directory snapshots. Iris selection is the final atomic commit.
    internal static void Apply(IEnumerable<string> paths, Action action)
    {
        var undo = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string path in paths)
            {
                if (!File.Exists(path)) { undo.Add(path, null); continue; }
                var backup = LocalFiles.Child(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
                PackIo.Copy(path, backup, false);
                undo.Add(path, backup);
            }
            try { action(); }
            catch
            {
                foreach (var (path, backup) in undo.Reverse())
                {
                    if (backup == null) File.Delete(path);
                    else File.Move(backup, path, true);
                }
                throw;
            }
        }
        finally
        {
            foreach (var backup in undo.Values)
                if (backup != null) File.Delete(backup);
        }
    }
}
