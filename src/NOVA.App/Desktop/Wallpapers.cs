using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Windows.Media.Editing;
using Windows.Storage;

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

    static string CacheOf(string video, string extension) => Path.Combine(AppPaths.Data, "fondos", $"video-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{video}|{File.GetLastWriteTimeUtc(video).Ticks}")))[..16]}{extension}");
    /// <summary>La imagen fija de un vídeo o GIF: es el fondo que ve Windows mientras el vídeo no está. Puede no existir aún.</summary>
    public static string StillOf(string video) => CacheOf(video, ".jpg");

    /// <returns>El archivo que se reproduce: el propio vídeo, o el GIF ya convertido.</returns>
    static async Task<string> PrepareVideoAsync(string video)
    {
        var (still, play) = (StillOf(video), Path.GetExtension(video).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? CacheOf(video, ".mp4") : video);
        Directory.CreateDirectory(Path.GetDirectoryName(still)!);
        if (play != video && !File.Exists(play)) await Task.Run(() => GifVideo.ConvertAsync(video, play));
        if (!File.Exists(still))
            try
            {
                var film = new MediaComposition(); film.Clips.Add(await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(play)));
                // A un tercio y no al principio: muchos vídeos empiezan en negro.
                using var frame = await film.GetThumbnailAsync(film.Duration / 3, 0, 0, VideoFramePrecision.NearestFrame);
                using (var f = File.Create(still + ".part")) await frame.AsStreamForRead().CopyToAsync(f);
                File.Move(still + ".part", still, true);
            }
            catch (Exception ex) when (ex is COMException or ArgumentException or NotSupportedException) { Log.Info("Imagen fija del vídeo: " + ex.Message); } // se queda el fondo que hubiera debajo
        foreach (var mine in new[] { still, play }) if (mine != video && File.Exists(mine)) File.SetLastWriteTimeUtc(mine, DateTime.UtcNow);
        foreach (var old in new DirectoryInfo(Path.GetDirectoryName(still)!).GetFiles("video-*").OrderByDescending(f => f.LastWriteTimeUtc).Skip(12)) try { old.Delete(); } catch (IOException) { }
        return play;
    }

    static readonly DispatcherTimer Rotation = new();
    static int turn, asked;
    static readonly Dictionary<string, int> Turns = [];
    static readonly SemaphoreSlim Busy = new(1);
    static Wallpapers() => Rotation.Tick += (_, _) => Next();

    /// <summary>Pasa al siguiente fondo: otra variación del estilo u otra imagen de la carpeta.</summary>
    /// <param name="monitor">Solo ese monitor; null, todos.</param>
    public static void Next(string? monitor = null)
    {
        if (monitor is null) turn++; else Turns[monitor] = Turns.GetValueOrDefault(monitor) + 1;
        _ = ApplyAsync(App.Settings.Look.Wallpaper);
    }

    public static async Task ApplyAsync(WallpaperSettings s)
    {
        int mine = ++asked; Rotation.Stop();
        await Busy.WaitAsync();
        try
        {
            if (mine != asked) return; // hay otra petición más nueva esperando
            var monitors = (await Sta.Run(DesktopShell.Monitors)).Select((m, i) => { var c = s.For(m.Id); return (m.Id, m.Bounds, c.Mode, c.Path, c.Style, Turn: turn + Turns.GetValueOrDefault(m.Id) + (s.DifferentPerMonitor ? i : 0)); }).ToList();
            if (s.RotateMinutes > 0 && monitors.Any(m => m.Mode is WallpaperMode.Folder or WallpaperMode.Generated)) { Rotation.Interval = TimeSpan.FromMinutes(s.RotateMinutes); Rotation.Start(); }
            if (monitors.All(m => m.Mode == WallpaperMode.None)) { LiveWallpaper.Hide(); return; }

            var films = new Dictionary<string, string>();
            foreach (var video in monitors.Where(m => m.Mode == WallpaperMode.Video).Select(m => m.Path).Distinct())
                try { if (File.Exists(video)) films[video] = await PrepareVideoAsync(video); else Log.Info("Fondo animado: ya no está el archivo"); }
                catch (Exception ex) { Log.Error("Fondo animado", ex); Unplayable(); } // los códecs de Windows avisan con excepciones muy distintas
            if (mine != asked) return;

            await Sta.Run(() =>
            {
                DesktopShell.RememberWallpapers(App.Settings); var w = DesktopShell.Wallpaper();
                foreach (var m in monitors)
                {
                    var file = m.Mode switch { WallpaperMode.Generated => Generate(m.Style, m.Bounds.Width, m.Bounds.Height, 7 + m.Turn), WallpaperMode.Folder => FromFolder(m.Path, m.Turn), WallpaperMode.Video => films.ContainsKey(m.Path) ? StillOf(m.Path) : null, WallpaperMode.Image => m.Path, _ => null };
                    if (file is not null && File.Exists(file) && w.GetWallpaper(m.Id) != file) w.SetWallpaper(m.Id, file);
                }
                w.SetPosition(4); // rellenar
                return 0;
            });
            if (mine != asked) return;
            LiveWallpaper.Show([.. monitors.Where(m => m.Mode == WallpaperMode.Video && films.ContainsKey(m.Path)).Select(m => (new System.Drawing.Rectangle(m.Bounds.Left, m.Bounds.Top, m.Bounds.Width, m.Bounds.Height), films[m.Path]))], Unplayable);
            App.SaveSettings();
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { Log.Error("Fondo de pantalla", ex); }
        finally { Busy.Release(); }

        static string? FromFolder(string path, int turn)
        {
            var images = Directory.Exists(path) ? Directory.GetFiles(path).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp").Order().ToArray() : [];
            return images.Length == 0 ? null : images[turn % images.Length];
        }
        static void Unplayable() => App.Current.Dispatcher.BeginInvoke(() => App.Notify("Fondo animado", "Windows no puede reproducir ese archivo. Prueba con un MP4 (H.264)."));
    }

    public static void Stop() { asked++; Rotation.Stop(); LiveWallpaper.Hide(); }
}
