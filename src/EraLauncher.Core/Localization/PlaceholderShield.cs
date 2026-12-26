using System.Text.RegularExpressions;

namespace EraLauncher.Core.Localization;

public sealed class PlaceholderShield
{
    private static readonly Regex Tokens = new(
        @"%(?:\d+\$)?[-#+ 0,(<]*\d*(?:\.\d+)?(?:[tT][a-zA-Z]|[a-zA-Z%])" +
        @"|\{[\w.:-]+(?:,[^{}\r\n]*)?\}|§[0-9a-fk-orx]|\\+[nrt]|\r\n|[\r\n\t]" +
        @"|<key(?:bind)?[.:=\s][^<>]+>|\[key(?:bind)?[.:=\s][^\]]+\]|key\.[\w.-]+|\[\[P\d+\]\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Anchor = new(@"\[\[P(\d+)\]\]", RegexOptions.NonBacktracking);
    private readonly string _source;
    private readonly List<string> _tokens = [];
    public string Masked { get; }

    public PlaceholderShield(string source)
    {
        _source = source;
        Masked = Tokens.Replace(source, match =>
        {
            _tokens.Add(match.Value);
            return $"[[P{_tokens.Count - 1}]]";
        });
    }

    public static bool Matches(string source, string result) =>
        Tokens.Matches(source).Select(m => m.Value).SequenceEqual(Tokens.Matches(result).Select(m => m.Value));

    public string Restore(string? translated)
    {
        if (string.IsNullOrWhiteSpace(translated)) return _source;
        int index = 0;
        bool valid = true;
        var result = Anchor.Replace(translated, m =>
        {
            if (index >= _tokens.Count || m.Value != $"[[P{index}]]") { valid = false; return ""; }
            return _tokens[index++];
        });
        return valid && index == _tokens.Count && Matches(_source, result) ? result : _source;
    }
}
