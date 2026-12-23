using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Nova.App.Desktop;

/// <summary>Convierte un GIF en vídeo una sola vez: el reproductor de Windows no los admite, y así lo dibuja la gráfica en vez del procesador.</summary>
// shortcut: carga todos los fotogramas en memoria mientras convierte; con un GIF enorme (cientos en Full HD) habría que leerlos de uno en uno.
static class GifVideo
{
    public static async Task ConvertAsync(string gif, string mp4)
    {
        using var input = File.OpenRead(gif);
        var frames = new GifBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames;
        int w = frames.Max(f => Number(f, "/imgdesc/Left") + f.PixelWidth), h = frames.Max(f => Number(f, "/imgdesc/Top") + f.PixelHeight);
        // El vídeo solo admite medidas pares, y Windows no codifica nada más pequeño de 48 puntos.
        int vw = Math.Max(48, w & ~1), vh = Math.Max(48, h & ~1);
        using var pictures = Compose(frames, w, h).GetEnumerator(); TimeSpan at = default;

        var source = new MediaStreamSource(new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)vw, (uint)vh))) { BufferTime = TimeSpan.Zero };
        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
        source.SampleRequested += (_, e) =>
        {
            if (!pictures.MoveNext()) return; // sin muestra: fin del vídeo
            var (pixels, length) = pictures.Current; var sample = MediaStreamSample.CreateFromBuffer(Crop(pixels, w, h, vw, vh).AsBuffer(), at); sample.Duration = length; at += length; e.Request.Sample = sample;
        };

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p); profile.Audio = null;
        profile.Video.Width = (uint)vw; profile.Video.Height = (uint)vh; profile.Video.FrameRate.Numerator = 30; profile.Video.FrameRate.Denominator = 1; profile.Video.Bitrate = (uint)Math.Clamp(vw * vh * 8L, 1_000_000, 40_000_000);
        // Se escribe aparte y se cambia de nombre al final: un corte a medias no deja un vídeo roto que se dé por bueno.
        var part = mp4 + ".part"; Directory.CreateDirectory(Path.GetDirectoryName(mp4)!); File.Create(part).Dispose();
        var file = await StorageFile.GetFileFromPathAsync(part);
        using (var output = await file.OpenAsync(FileAccessMode.ReadWrite))
        {
            var job = await new MediaTranscoder { HardwareAccelerationEnabled = true }.PrepareMediaStreamSourceTranscodeAsync(source, output, profile);
            if (!job.CanTranscode) throw new NotSupportedException("Windows no puede convertir este GIF: " + job.FailureReason);
            await job.TranscodeAsync();
        }
        File.Move(part, mp4, true);
    }

    /// <summary>Los fotogramas completos, uno a uno. La matriz se reutiliza: hay que copiarla antes de pedir el siguiente.</summary>
    internal static IEnumerable<(byte[] Pixels, TimeSpan Length)> Compose(IReadOnlyList<BitmapFrame> frames, int w, int h)
    {
        var canvas = new byte[w * h * 4];
        foreach (var f in frames)
        {
            int after = Number(f, "/grctlext/Disposal"); var before = after == 3 ? (byte[])canvas.Clone() : null; var zone = Draw(f, canvas, w); yield return (canvas, Delay(f));
            if (before is not null) canvas = before; else if (after == 2) for (int y = zone.Y; y < zone.Y + zone.Height; y++) Array.Clear(canvas, (y * w + zone.X) * 4, zone.Width * 4);
        }
    }

    static int Number(BitmapFrame f, string query) => f.Metadata is BitmapMetadata m && m.ContainsQuery(query) ? Convert.ToInt32(m.GetQuery(query)) : 0;
    /// <summary>Como los navegadores: una pausa de menos de 20 ms cuenta como 100.</summary>
    static TimeSpan Delay(BitmapFrame f) { int d = Number(f, "/grctlext/Delay"); return TimeSpan.FromMilliseconds(d < 2 ? 100 : d * 10); }

    /// <summary>Cada fotograma solo trae lo que cambia: se pinta encima de lo anterior y lo transparente no se toca.</summary>
    static Int32Rect Draw(BitmapFrame f, byte[] canvas, int width)
    {
        var flat = new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight, left = Number(f, "/imgdesc/Left"), top = Number(f, "/imgdesc/Top");
        var px = new byte[w * h * 4]; flat.CopyPixels(px, w * 4, 0);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) { int s = (y * w + x) * 4; if (px[s + 3] != 0) px.AsSpan(s, 4).CopyTo(canvas.AsSpan(((top + y) * width + left + x) * 4)); }
        return new(left, top, w, h);
    }

    static byte[] Crop(byte[] canvas, int w, int h, int vw, int vh)
    {
        var px = new byte[vw * vh * 4];
        for (int y = 0; y < Math.Min(h, vh); y++) canvas.AsSpan(y * w * 4, Math.Min(w, vw) * 4).CopyTo(px.AsSpan(y * vw * 4));
        for (int i = 3; i < px.Length; i += 4) px[i] = 255; // lo transparente queda negro
        return px;
    }
}
