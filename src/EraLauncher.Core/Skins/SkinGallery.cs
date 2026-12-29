using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Skins;

[JsonConverter(typeof(JsonStringEnumConverter))]
internal sealed class SkinGallery(HttpClient _http)
{
    public async Task<SkinGalleryPage> ListFeaturedSkinsAsync(
        string? query = null,
        int page = 1,
        string sort = "likes",
        string filter = "skin",
        CancellationToken ct = default)
    {
        var items = new List<SkinGalleryItem>();
        var safePage = Math.Max(1, page);
        var safeSort = sort.Equals("time", StringComparison.OrdinalIgnoreCase) ? "time" : "likes";
        var safeFilter = filter.Equals("cape", StringComparison.OrdinalIgnoreCase) ? "cape" : "skin";
        var hasMore = false;
        int? totalPages = null;
        int? totalCount = null;

        // Live LittleSkin public skin library API (20 rich Chinese community skins/page + 3D preview + raw PNG)
        try
        {
            var kw = Uri.EscapeDataString((query ?? "").Trim());
            var url = $"https://littleskin.cn/skinlib/list?filter={safeFilter}&sort={safeSort}&page={safePage}&keyword={kw}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd($"StarEraLauncher/{Updates.UpdateService.CurrentVersion}");
            req.Headers.Accept.ParseAdd("application/json");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            using var resp = await _http.SendAsync(req, cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                var root = doc.RootElement;
                if (root.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        if (!el.TryGetProperty("tid", out var tEl) || !tEl.TryGetInt32(out var tid)) continue;
                        var name = el.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? $"皮肤 #{tid}" : $"皮肤 #{tid}";
                        var type = el.TryGetProperty("type", out var tyEl) ? tyEl.GetString() ?? "steve" : "steve";
                        var likes = el.TryGetProperty("likes", out var lEl) && lEl.TryGetInt32(out var lk) ? lk : 0;
                        var author = el.TryGetProperty("nickname", out var auEl) && auEl.ValueKind == JsonValueKind.String
                            ? auEl.GetString() ?? "LittleSkin 社区"
                            : "LittleSkin 社区";
                        var isHd = el.TryGetProperty("hd", out var hdEl) && hdEl.ValueKind == JsonValueKind.True;

                        var isSlim = type.Equals("alex", StringComparison.OrdinalIgnoreCase);
                        var tags = new List<string> { isSlim ? "Alex 细臂" : "Steve 粗臂" };
                        if (isHd) tags.Add("高清皮肤");

                        items.Add(new SkinGalleryItem
                        {
                            Id = $"ls-{tid}",
                            Name = name,
                            Author = author,
                            Model = isSlim ? "slim" : "classic",
                            PreviewUrl = $"https://littleskin.cn/preview/{tid}?height=240",
                            TextureUrl = $"https://littleskin.cn/raw/{tid}",
                            SourceUrl = $"https://littleskin.cn/skinlib/show/{tid}",
                            SourceName = "LittleSkin",
                            Likes = likes,
                            IsHd = isHd,
                            Tags = tags
                        });
                    }
                    if (root.TryGetProperty("last_page", out var lpEl) && lpEl.TryGetInt32(out var lp) && lp > 0)
                        totalPages = lp;
                    if (root.TryGetProperty("total", out var totEl) && totEl.TryGetInt32(out var tot) && tot >= 0)
                        totalCount = tot;
                    if (root.TryGetProperty("next_page_url", out var nextEl))
                        hasMore = nextEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(nextEl.GetString());
                    else if (totalPages.HasValue)
                        hasMore = safePage < totalPages.Value;
                    else
                        hasMore = items.Count >= 16;
                }
            }
        }
        catch { }

        // Secondary fallback: MineSkin v2 live public gallery if LittleSkin is unreachable on page 1
        if (items.Count == 0 && safePage == 1 && string.IsNullOrWhiteSpace(query))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.mineskin.org/v2/skins?size=20");
                req.Headers.UserAgent.ParseAdd($"StarEraLauncher/{Updates.UpdateService.CurrentVersion}");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(6));
                using var resp = await _http.SendAsync(req, cts.Token);
                if (resp.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                    if (doc.RootElement.TryGetProperty("skins", out var skins) && skins.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var s in skins.EnumerateArray())
                        {
                            var uuid = s.TryGetProperty("uuid", out var u) ? u.GetString() ?? "" : "";
                            var shortId = s.TryGetProperty("shortId", out var si) ? si.GetString() ?? uuid : uuid;
                            var tex = s.TryGetProperty("texture", out var tx) ? tx.GetString() ?? "" : "";
                            var name = s.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(nm.GetString())
                                ? nm.GetString()!
                                : $"MineSkin #{shortId}";
                            if (string.IsNullOrWhiteSpace(tex)) continue;
                            var texUrl = $"https://textures.minecraft.net/texture/{tex}";
                            items.Add(new SkinGalleryItem
                            {
                                Id = $"ms-{shortId}",
                                Name = name,
                                Author = "MineSkin",
                                Model = "classic",
                                PreviewUrl = $"https://visage.surgeplay.com/full/240/{uuid}",
                                TextureUrl = texUrl,
                                SourceUrl = $"https://mineskin.org/{shortId}",
                                SourceName = "MineSkin",
                                Likes = 0,
                                Tags = new() { "MineSkin" }
                            });
                        }
                    }
                }
            }
            catch { }
        }

        return new SkinGalleryPage(safePage, hasMore, items, totalPages, totalCount);
    }

}
