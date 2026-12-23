using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Fondos propios, dibujados a la resolución exacta de cada monitor.</summary>
static class Wallpapers
{
    public sealed record Style(string Name, bool Hills, string[] Colors);
    public static readonly Style[] Styles =
    [
        new("Aurora", false, ["#070B1C", "#12306B", "#1FA693", "#6846D6", "#0A1230"]), new("Océano", false, ["#04131F", "#0B4A6F", "#1C8FB5", "#0A2A48", "#5CC8D7"]),
        new("Amanecer", false, ["#21152F", "#C9604B", "#F0B67F", "#7B4B8A", "#2C1B40"]), new("Neón", false, ["#08050F", "#D42A78", "#00BFB2", "#4B23C4", "#0B0716"]),
        new("Bosque", false, ["#0A1410", "#1B4A37", "#6D9C5C", "#0F2A20", "#234F4A"]), new("Grafito", false, ["#0D0F13", "#1C2129", "#2B323E", "#12151A", "#232A35"]),
        new("Bruma clara", false, ["#EEF1FA", "#C7D3FA", "#F4D8E4", "#DCECF7", "#F7F3EC"]), new("Dunas", true, ["#F0C49C", "#D98C66", "#B0604A", "#7F3F3B", "#51282F", "#2C171F"]),
        new("Montañas", true, ["#8FA9C8", "#6C88AE", "#4A668E", "#304A6E", "#1D3050", "#0F1B30"]), new("Medianoche", true, ["#2A2E5B", "#20254B", "#181C3B", "#11142B", "#0B0D1D", "#06070F"]),
        new("Sakura", true, ["#F6D9DC", "#E8B0BC", "#CC8199", "#985877", "#5F3656", "#351E38"]),
    ];

    public static BitmapSource Render(Style style, int w, int h, int seed)
    {
        var c = style.Colors.Select(x => Theme.Parse(x)).Select(x => (R: (float)x.R, G: (float)x.G, B: (float)x.B)).ToArray();
        var rnd = new Random(seed);
        var px = new byte[w * h * 4];
        float aspect = (float)w / h;
        var blobs = Enumerable.Range(0, 7).Select(i => (X: rnd.NextSingle() * aspect, Y: rnd.NextSingle(), S: 0.22f + rnd.NextSingle() * 0.28f, C: c[1 + i % (c.Length - 1)])).ToArray();
        float p1 = rnd.NextSingle() * 6.28f, p2 = rnd.NextSingle() * 6.28f;
        var waves = Enumerable.Range(0, c.Length).Select(_ => (A: rnd.NextSingle() * 6.28f, B: rnd.NextSingle() * 6.28f, C: rnd.NextSingle() * 6.28f)).ToArray();
        Parallel.For(0, h, y =>
        {
            uint noise = (uint)(y * 7919 + seed) | 1;
            float v = (float)y / h;
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / h, r, g, b;
                if (style.Hills)
                {
                    // Cielo degradado y capas de colinas, de la más lejana a la más cercana.
                    float t = Math.Min(1, v / 0.75f);
                    (r, g, b) = Mix(Lift(c[0], 1.12f), Lift(c[1], 1.04f), t);
                    for (int i = 1; i < c.Length; i++)
                    {
                        var k = waves[i]; float f = 0.9f + i * 0.25f;
                        float top = 0.34f + i * 0.105f + 0.045f * MathF.Sin(u * f * 1.7f + k.A) + 0.022f * MathF.Sin(u * f * 4.1f + k.B) + 0.007f * MathF.Sin(u * f * 11f + k.C);
                        float cover = Math.Clamp((v - top) * h + 0.5f, 0, 1);
                        if (cover <= 0) continue;
                        var far = i + 1 < c.Length ? c[i + 1] : c[i];
                        var body = Mix(c[i], far, Math.Clamp((v - top) * 2.6f, 0, 0.75f));
                        (r, g, b) = Mix((r, g, b), body, cover);
                    }
                }
                else
                {
                    float wx = u + 0.09f * MathF.Sin(v * 5.2f + p1) + 0.04f * MathF.Sin(v * 11f + p2), wy = v + 0.08f * MathF.Sin(u * 3.7f + p2);
                    float sum = 0.55f; r = c[0].R * sum; g = c[0].G * sum; b = c[0].B * sum;
                    foreach (var q in blobs)
                    {
                        float dx = wx - q.X, dy = wy - q.Y, a = MathF.Exp(-(dx * dx + dy * dy) / (2 * q.S * q.S)); a *= a * 1.6f;
                        r += q.C.R * a; g += q.C.G * a; b += q.C.B * a; sum += a;
                    }
                    r /= sum; g /= sum; b /= sum;
                }
                // Ruido mínimo: sin él, los degradados suaves se ven a franjas en 8 bits.
                noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
                float n = (noise & 1023) / 1023f * 1.6f - 0.8f;
                int o = (y * w + x) * 4;
                px[o] = B(b + n); px[o + 1] = B(g + n); px[o + 2] = B(r + n); px[o + 3] = 255;
            }
        });
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        image.Freeze();
        return image;

        static byte B(float f) => (byte)Math.Clamp(f + 0.5f, 0, 255);
        static (float R, float G, float B) Mix((float R, float G, float B) a, (float R, float G, float B) b, float t) => (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        static (float R, float G, float B) Lift((float R, float G, float B) a, float k) => (a.R * k, a.G * k, a.B * k);
    }

    static string Generate(string style, int w, int h, int seed)
    {
        var s = Styles.FirstOrDefault(x => x.Name == style) ?? Styles[0];
        var dir = Path.Combine(AppPaths.Data, "fondos");
        var file = Path.Combine(dir, $"{s.Name}-{w}x{h}-{seed}.png");
        if (File.Exists(file)) return file;
        Directory.CreateDirectory(dir);
        foreach (var old in new DirectoryInfo(dir).GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc).Skip(12)) try { old.Delete(); } catch (IOException) { }
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(Render(s, w, h, seed)) } };
        using var stream = File.Create(file);
        png.Save(stream);
        return file;
    }

    static readonly DispatcherTimer Rotation = new();
    static int turn;
    static readonly SemaphoreSlim Busy = new(1);
    static Wallpapers() => Rotation.Tick += (_, _) => Next();

    /// <summary>Pasa al siguiente fondo: otra variación del estilo u otra imagen de la carpeta.</summary>
    public static void Next() { turn++; _ = ApplyAsync(App.Settings.Look.Wallpaper); }

    public static async Task ApplyAsync(WallpaperSettings s)
    {
        Rotation.Stop();
        if (s.RotateMinutes > 0 && s.Mode is WallpaperMode.Folder or WallpaperMode.Generated) { Rotation.Interval = TimeSpan.FromMinutes(Math.Max(1, s.RotateMinutes)); Rotation.Start(); }
        if (s.Mode == WallpaperMode.None) return;
        await Busy.WaitAsync();
        try
        {
            int n = turn; var (mode, path, style, each) = (s.Mode, s.Path, s.Style, s.DifferentPerMonitor);
            await Sta.Run(() =>
            {
                DesktopShell.RememberWallpapers(App.Settings);
                var monitors = DesktopShell.Monitors(); var w = DesktopShell.Wallpaper();
                var images = mode == WallpaperMode.Folder && Directory.Exists(path) ? Directory.GetFiles(path).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp").Order().ToArray() : [];
                for (int i = 0; i < monitors.Count; i++)
                {
                    var (id, r) = monitors[i]; int k = n + (each ? i : 0);
                    var file = mode switch { WallpaperMode.Generated => Generate(style, r.Width, r.Height, 7 + k), WallpaperMode.Folder => images.Length == 0 ? null : images[k % images.Length], _ => path };
                    if (file is not null && File.Exists(file)) w.SetWallpaper(id, file);
                }
                w.SetPosition(4); // rellenar
                return 0;
            });
            App.SaveSettings();
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { Log.Error("Fondo de pantalla", ex); }
        finally { Busy.Release(); }
    }

    public static void Stop() => Rotation.Stop();
}
