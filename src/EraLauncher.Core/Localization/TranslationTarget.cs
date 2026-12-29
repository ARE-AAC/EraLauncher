using System.Text.RegularExpressions;

namespace EraLauncher.Core.Localization;

public sealed record TranslationTarget(
    string Code,
    string SourceLocale,
    string FallbackSourceLocale,
    string PackName,
    string ShaderSuffix,
    string Description,
    string PromptLanguage,
    bool UseCfpa)
{
    public static readonly TranslationTarget ZhCn = new(
        "zh_cn", "en_us", "zh_tw", "EraAutoChinese.zip", ".EraZH.zip",
        "浮星 · 本地简体中文补全", "简体中文", true);

    public static readonly TranslationTarget ZhTw = new(
        "zh_tw", "zh_cn", "en_us", "EraAutoTraditional.zip", ".EraTW.zip",
        "浮星 · 本機繁體中文補全", "繁體中文", false);

    public static readonly TranslationTarget EnUs = new(
        "en_us", "zh_cn", "zh_tw", "EraAutoEnglish.zip", ".EraEN.zip",
        "StarEra · Local English Patch", "natural idiomatic Minecraft English", false);

    public static readonly TranslationTarget[] All = [ZhCn, ZhTw, EnUs];

    public static TranslationTarget Resolve(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return ZhCn;
        var v = raw.Trim().ToLowerInvariant().Replace('-', '_');
        return v switch
        {
            "en_us" or "en" => EnUs,
            "zh_tw" or "zh_hk" or "zh_hant" => ZhTw,
            _ => ZhCn
        };
    }

    public static bool IsGeneratedPack(string fileName)
        => All.Any(t => t.PackName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
           || fileName.Equals(Launch.OfflineSkinPackWriter.PackName, StringComparison.OrdinalIgnoreCase);

    public static bool IsReservedShaderSuffix(string name)
        => All.Any(t => name.EndsWith(t.ShaderSuffix, StringComparison.OrdinalIgnoreCase));

    public string CacheDomain(string domain) => Code == "zh_cn" ? domain : $"{Code}:{domain}";

    public bool IsValidOutput(string source, string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate == source) return false;
        if (Code == "en_us")
            return Regex.IsMatch(candidate, @"[A-Za-z]") && !Regex.IsMatch(candidate, @"[\u3400-\u9fff]");
        return Regex.IsMatch(candidate, @"[\u3400-\u9fff]");
    }

    public bool NeedsTranslation(string sourceText, string? existingTarget)
    {
        if (string.IsNullOrWhiteSpace(existingTarget)) return true;
        if (Code == "en_us")
        {
            // Catch Chinese-authored mods that put Chinese text directly inside en_us.json
            return Regex.IsMatch(existingTarget, @"[\u3400-\u9fff]");
        }
        return false;
    }

    public bool LooksLikeSourceText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (Code == "en_us") return Regex.IsMatch(text, @"[\u3400-\u9fff]");
        return true;
    }
}
