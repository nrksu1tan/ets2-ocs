using System.Text.Json;

namespace Ocs.Core;

public sealed record Release(Version Version, string Tag, string Page, string Notes, string? ZipUrl, long ZipSize);

// GitHub "latest release" JSON → what the updater needs. Only assets of the same repository count.
public static class ReleaseFeed
{
    public static Version? ParseVersion(string tag)
    {
        var core = tag.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        if (!core.Contains('.')) core += ".0";
        return Version.TryParse(core, out var v) ? v : null;
    }

    public static Release? Parse(string json, string repo)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean()) return null;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        if (ParseVersion(tag) is not { } version) return null;
        string? zip = null;
        long size = 0;
        if (root.TryGetProperty("assets", out var assets))
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                var url = a.GetProperty("browser_download_url").GetString() ?? "";
                if (!name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase)) continue;
                if (!url.StartsWith($"https://github.com/{repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) continue;
                zip = url;
                size = a.TryGetProperty("size", out var s) ? s.GetInt64() : 0;
            }
        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() : null;
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() : null;
        return new Release(version, tag, page ?? $"https://github.com/{repo}/releases", notes ?? "", zip, size);
    }
}
