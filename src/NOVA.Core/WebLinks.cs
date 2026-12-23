using System.Globalization;
using System.Text.RegularExpressions;

namespace Nova.Core;

/// <summary>Accesos a webs: dirección, nombre y dónde publica cada una su logo.</summary>
public static partial class WebLinks
{
    public static readonly (string Name, string Url)[] Presets =
    [
        ("YouTube", "https://www.youtube.com"), ("Netflix", "https://www.netflix.com"), ("Prime Video", "https://www.primevideo.com"), ("HBO Max", "https://play.hbomax.com"), ("Disney+", "https://www.disneyplus.com"), ("Twitch", "https://www.twitch.tv"),
        ("Movistar Plus+", "https://ver.movistarplus.es"), ("RTVE Play", "https://www.rtve.es/play"), ("Atresplayer", "https://www.atresplayer.com"), ("Filmin", "https://www.filmin.es"), ("DAZN", "https://www.dazn.com"), ("Crunchyroll", "https://www.crunchyroll.com"), ("Apple TV", "https://tv.apple.com"), ("Spotify", "https://open.spotify.com"), ("YouTube Music", "https://music.youtube.com"),
    ];
    /// <summary>Con las que empieza el grupo Streaming.</summary>
    public const int Popular = 6;

    public static bool IsWeb(string path) => path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    /// <summary>«youtube.com» → «https://youtube.com». null si no es una dirección web: nunca se abre otra cosa (file:, javascript:, programas…).</summary>
    public static string? Normalize(string text)
    {
        text = text.Trim(); if (text.Length is 0 or > 2000 || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://")) text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) && u.UserInfo.Length == 0 && (u.Host.Contains('.') || u.IsLoopback) ? text : null;
    }

    public static string NameOf(string url)
    {
        var host = Bare(url); if (Presets.FirstOrDefault(p => Bare(p.Url) == host).Name is { } known) return known;
        var parts = host.Split('.'); var name = parts.Length == 1 || parts.All(p => p.All(char.IsDigit)) ? host : parts.Length > 2 && parts[^2].Length <= 3 ? parts[^3] : parts[^2]; // bbc.co.uk → Bbc
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name);
    }
    static string Bare(string url) { var h = new Uri(url).Host.ToLowerInvariant(); return h.StartsWith("www.") ? h[4..] : h; }

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase, 2000)] private static partial Regex Link();
    [GeneratedRegex(@"\b(rel|href|sizes)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase, 2000)] private static partial Regex Attribute();

    /// <summary>Logos que anuncia la página, del más grande al más pequeño, y al final los sitios habituales.</summary>
    public static List<string> Icons(string html, Uri page)
    {
        var found = new List<(int Size, string Url)>();
        foreach (Match m in Link().Matches(html))
        {
            string rel = "", href = "", sizes = "";
            foreach (Match a in Attribute().Matches(m.Value)) { var v = a.Groups[2].Value + a.Groups[3].Value + a.Groups[4].Value; switch (a.Groups[1].Value.ToLowerInvariant()) { case "rel": rel = v.ToLowerInvariant(); break; case "href": href = System.Net.WebUtility.HtmlDecode(v); break; default: sizes = v; break; } }
            if (!rel.Contains("icon") || rel.Contains("mask") || href.Length == 0 || href.StartsWith("data:") || !Uri.TryCreate(page, href, out var u) || !IsWeb(u.AbsoluteUri) || u.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
            found.Add((int.TryParse(sizes.Split('x', 'X')[0], out var n) ? n : rel.Contains("apple") ? 180 : 40, u.AbsoluteUri));
        }
        return [.. found.OrderByDescending(f => f.Size).Select(f => f.Url).Append(new Uri(page, "/apple-touch-icon.png").AbsoluteUri).Append(new Uri(page, "/favicon.ico").AbsoluteUri).Distinct().Take(6)];
    }
}
