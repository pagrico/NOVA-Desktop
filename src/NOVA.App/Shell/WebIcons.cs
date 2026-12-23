using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova.Core;

namespace Nova.App.Shell;

/// <summary>Logo de una web. Se pide a la propia web, una sola vez, y se guarda en disco; ningún otro servicio sabe qué webs se usan.</summary>
static class WebIcons
{
    const int Side = 192;
    static readonly HttpClient Http = Client();
    static readonly ConcurrentDictionary<string, Task<BitmapSource?>> Known = new();
    static HttpClient Client() { var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15), DefaultRequestVersion = System.Net.HttpVersion.Version20 }; c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0"); return c; }

    public static async Task<ImageSource?> LoadAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var page)) return null;
        var icon = await Known.GetOrAdd(page.Host.ToLowerInvariant(), host => Task.Run(() => Read(host, page)));
        if (icon is not null) return icon;
        // Sin conexión, por ejemplo: se vuelve a intentar pasado un rato, no en cada dibujado.
        _ = Task.Delay(TimeSpan.FromMinutes(5)).ContinueWith(_ => Known.TryRemove(page.Host.ToLowerInvariant(), out var _));
        return Letter(url);
    }

    static async Task<BitmapSource?> Read(string host, Uri page)
    {
        var file = Path.Combine(AppPaths.Data, "logos", string.Concat(host.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_')) + ".png");
        try
        {
            if (File.Exists(file)) return Decode(await File.ReadAllBytesAsync(file));
            var (html, at) = ("", page);
            try { using var r = await Http.GetAsync(page, HttpCompletionOption.ResponseHeadersRead); html = Encoding.UTF8.GetString(await Limited(r, 6_000_000)); at = r.RequestMessage?.RequestUri ?? page; if (Site(at) != Site(page) || at.Host.StartsWith("consent.")) (html, at) = ("", page); } catch (HttpRequestException ex) { Log.Info($"Logo de {host}: {ex.Message}"); }
            foreach (var u in WebLinks.Icons(html, at))
            {
                try
                {
                    using var r = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead); if (!r.IsSuccessStatusCode) { Log.Info($"Logo descartado {u}: {(int)r.StatusCode}"); continue; }
                    var icon = Round(Decode(await Limited(r, 2_000_000)));
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!); using var s = File.Create(file); new PngBitmapEncoder { Frames = { BitmapFrame.Create(icon) } }.Save(s);
                    return icon;
                }
                catch (Exception ex) when (ex is HttpRequestException or NotSupportedException or FileFormatException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException) { Log.Info($"Logo descartado {u}: {ex.Message}"); } // no era una imagen: el siguiente
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TaskCanceledException or NotSupportedException or FileFormatException or System.Text.RegularExpressions.RegexMatchTimeoutException) { Log.Info($"Logo de {host}: {ex.Message}"); }
        return null;
    }

    /// <summary>Si la web redirige a otra (a un aviso de cookies, por ejemplo), el logo de esa otra no sirve.</summary>
    static string Site(Uri u) => string.Join('.', u.Host.Split('.').TakeLast(2));

    static async Task<byte[]> Limited(HttpResponseMessage r, int max)
    {
        using var s = await r.Content.ReadAsStreamAsync(); var all = new MemoryStream(); var part = new byte[65536]; int n;
        while (all.Length < max && (n = await s.ReadAsync(part)) > 0) all.Write(part, 0, n);
        return all.ToArray();
    }

    static BitmapSource Decode(byte[] data)
    {
        var d = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad); var f = d.Frames.MaxBy(f => f.PixelWidth)!; // un .ico trae varios tamaños
        if (f.PixelWidth > 4096 || f.PixelHeight > 4096) throw new NotSupportedException("Logo demasiado grande");
        f.Freeze(); return f;
    }

    static BitmapSource Round(BitmapSource icon)
    {
        var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); double k = Side / (double)Math.Max(icon.PixelWidth, icon.PixelHeight), w = icon.PixelWidth * k, h = icon.PixelHeight * k; var at = new Rect((Side - w) / 2, (Side - h) / 2, w, h);
        using (var dc = v.RenderOpen())
        {
            // Un logo suelto muy oscuro o muy claro no se vería sobre todos los temas: lleva su propia base.
            if (Base(icon) is { } plate) { dc.DrawRoundedRectangle(plate, null, new(0, 0, Side, Side), Side * 0.22, Side * 0.22); at.Inflate(-at.Width * 0.13, -at.Height * 0.13); }
            else dc.PushClip(new RectangleGeometry(at, Side * 0.22, Side * 0.22));
            dc.DrawImage(icon, at);
        }
        var b = new RenderTargetBitmap(Side, Side, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b;
    }

    static Brush? Base(BitmapSource icon)
    {
        var px = Small(icon); double ink = 0, light = 0;
        for (int i = 0; i < px.Length; i += 4) { double a = px[i + 3] / 255.0; ink += a; light += a * (0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2]); }
        if (ink < 1 || ink > px.Length / 4 * 0.8) return null; // llena el cuadro: ya trae su fondo
        return light / ink < 60 ? Brushes.White : light / ink > 225 ? new SolidColorBrush(Color.FromRgb(20, 22, 28)) : null;
    }
    static byte[] Small(BitmapSource s)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(s, new ScaleTransform(24.0 / s.PixelWidth, 24.0 / s.PixelHeight)), PixelFormats.Bgra32, null, 0); var px = new byte[small.PixelWidth * small.PixelHeight * 4]; small.CopyPixels(px, small.PixelWidth * 4, 0); return px;
    }

    static ImageSource Letter(string url)
    {
        var name = WebLinks.NameOf(url); var color = Colors[name.Sum(c => c) % Colors.Length]; var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null, new(0, 0, Side, Side), Side * 0.22, Side * 0.22);
            var t = new FormattedText(name[..1].ToUpperInvariant(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new("Segoe UI Semibold"), Side * 0.56, Brushes.White, 1); dc.DrawText(t, new((Side - t.Width) / 2, (Side - t.Height) / 2));
        }
        var b = new RenderTargetBitmap(Side, Side, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b;
    }
    static readonly Color[] Colors = [Color.FromRgb(88, 110, 245), Color.FromRgb(20, 160, 150), Color.FromRgb(230, 110, 60), Color.FromRgb(200, 70, 130), Color.FromRgb(120, 90, 220)];

    /// <summary>El color que más pesa en el logo, para teñir su tarjeta.</summary>
    public static Color Tint(ImageSource? icon)
    {
        if (icon is not BitmapSource s) return Color.FromRgb(120, 130, 150);
        var px = Small(s);
        double r = 0, g = 0, b = 0, sum = 0.001;
        for (int i = 0; i < px.Length; i += 4) { double most = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), least = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2])), k = px[i + 3] / 255.0 * (0.02 + (most - least) / 255); b += px[i] * k; g += px[i + 1] * k; r += px[i + 2] * k; sum += k; }
        return Color.FromRgb((byte)(r / sum), (byte)(g / sum), (byte)(b / sum));
    }
}
