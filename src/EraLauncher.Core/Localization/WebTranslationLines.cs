using System.Text;
using System.Text.RegularExpressions;

namespace EraLauncher.Core.Localization;

/// <summary>Line count alone cannot detect reordered rows. Uncertain batches fall back to singles.</summary>
internal static class WebTranslationLines
{
    private static readonly Regex MarkerAny = new(@"[\[【]\s*ERA\s*\d+\s*[\]】]", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex TrailingMarker = new(@"^(?<text>.+?)\s*[\[【]\s*ERA\s*(?<idx>\d+)\s*[\]】](?<tail>[。．\.！？!?；;，,]?)$",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    private static bool SingleLine(string s) =>
        !Regex.IsMatch(s, @"[\r\n\v\f\u0085\u2028\u2029]") && !MarkerAny.IsMatch(s);

    internal static bool CanAppend(List<string> batch, string next, int maxUtf8Bytes = 480)
    {
        if (batch.Count >= 8 || !SingleLine(next) || !SingleLine(batch[0])) return false;
        if (Regex.IsMatch(batch[0], @"[\u3400-\u9fff]") != Regex.IsMatch(next, @"[\u3400-\u9fff]")) return false;
        return Encoding.UTF8.GetByteCount(Join(batch.Append(next))) <= maxUtf8Bytes;
    }

    internal static string Join(IEnumerable<string> batch) =>
        string.Join('\n', batch.Select((s, index) => $"{s} [ERA{index}]"));

    internal static bool TryAlign(string? raw, int count, out string[] lines)
    {
        lines = [];
        if (raw == null || count is < 2 or > 8) return false;
        var rows = raw.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries);
        if (rows.Length != count) return false;
        for (int i = 0; i < count; i++)
        {
            var m = TrailingMarker.Match(rows[i]);
            if (!m.Success || !int.TryParse(m.Groups["idx"].Value, out var idx) || idx != i) return false;
            var text = (m.Groups["text"].Value.Trim() + m.Groups["tail"].Value).Trim();
            if (text.Length == 0 || !SingleLine(text)) return false;
            rows[i] = text;
        }
        lines = rows;
        return true;
    }
}
