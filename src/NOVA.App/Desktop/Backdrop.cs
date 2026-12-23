using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova.App.Shell;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Cuánta luz tiene el fondo de escritorio en una zona. shortcut: lee la imagen de Windows como si estuviera en «Rellenar» y no ve fondos animados de otros programas; en esos casos se elige el color del texto a mano.</summary>
static class Backdrop
{
    sealed record Small(string Key, int Width, int Height, byte[] Pixels, int FullWidth, int FullHeight);
    static readonly Lock Gate = new();
    static readonly List<Small> Cache = []; // una miniatura por monitor

    /// <returns>Luminancia media de 0 a 1; null si no se puede saber.</returns>
    public static Task<double?> LuminanceAsync(System.Drawing.Rectangle zone) => Sta.Run(() =>
    {
        try
        {
            var w = DesktopShell.Wallpaper(); var center = new System.Drawing.Point(zone.Left + zone.Width / 2, zone.Top + zone.Height / 2);
            foreach (var (id, r) in DesktopShell.Monitors())
            {
                if (center.X < r.Left || center.X >= r.Right || center.Y < r.Top || center.Y >= r.Bottom) continue;
                var path = w.GetWallpaper(id);
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) { var c = w.GetBackgroundColor(); return Legibility.Luminance((byte)c, (byte)(c >> 8), (byte)(c >> 16)); }
                var s = Load(path); var u = Legibility.Under(s.FullWidth, s.FullHeight, r.Width, r.Height, zone.Left - r.Left, zone.Top - r.Top, zone.Width, zone.Height);
                int left = Math.Min((int)(u.Left * s.Width), s.Width - 1), top = Math.Min((int)(u.Top * s.Height), s.Height - 1), right = Math.Clamp((int)Math.Ceiling(u.Right * s.Width), left + 1, s.Width), bottom = Math.Clamp((int)Math.Ceiling(u.Bottom * s.Height), top + 1, s.Height); double sum = 0;
                for (int y = top; y < bottom; y++) for (int x = left; x < right; x++) { int o = (y * s.Width + x) * 4; sum += Legibility.Luminance(s.Pixels[o + 2], s.Pixels[o + 1], s.Pixels[o]); }
                return sum / ((right - left) * (bottom - top));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException) { Log.Info("Luz del fondo: " + ex.Message); }
        return (double?)null;
    });

    static Small Load(string path)
    {
        var key = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}";
        lock (Gate)
        {
            if (Cache.FirstOrDefault(s => s.Key == key) is { } done) return done;
            int fullW, fullH; using (var f = File.OpenRead(path)) { var head = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]; (fullW, fullH) = (head.PixelWidth, head.PixelHeight); }
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache; b.DecodePixelWidth = 160; b.UriSource = new(path); b.EndInit();
            var flat = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0); var px = new byte[flat.PixelWidth * flat.PixelHeight * 4]; flat.CopyPixels(px, flat.PixelWidth * 4, 0);
            var small = new Small(key, flat.PixelWidth, flat.PixelHeight, px, fullW, fullH); if (Cache.Count >= 6) Cache.RemoveAt(0); Cache.Add(small); return small;
        }
    }
}
