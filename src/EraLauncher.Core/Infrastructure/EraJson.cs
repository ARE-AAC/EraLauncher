using System.Text.Encodings.Web;
using System.Text.Json;

namespace EraLauncher.Core.Infrastructure;

public static class EraJson
{
    public static JsonSerializerOptions Web { get; } = Create(false);
    public static JsonSerializerOptions File { get; } = Create(true);
    // Third party exports define their own (case-sensitive) wire keys.
    internal static JsonSerializerOptions Exact { get; } = Create(true, false);

    private static JsonSerializerOptions Create(bool indent, bool web = true)
    {
        var options = new JsonSerializerOptions(web ? JsonSerializerDefaults.Web : JsonSerializerDefaults.General)
        {
            WriteIndented = indent,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    internal static T Read<T>(string text)
    {
        try { return JsonSerializer.Deserialize<T>(text, Web) ?? throw new InvalidDataException("JSON 内容为空。"); }
        catch (JsonException e) { throw new InvalidDataException("JSON 格式错误：" + e.Path, e); }
    }
}
