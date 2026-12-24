using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nova.App.Ui;

/// <summary>Leer fotos de cualquier tamaño sin gastar más memoria de la que hace falta.</summary>
static class Pictures
{
    /// <param name="limit">Lado mayor, en puntos. 0: a su tamaño.</param>
    /// <returns>La imagen tal como está en el archivo, su tamaño real y cuánto hay que girarla para verla derecha.</returns>
    public static (BitmapImage Image, int Width, int Height, int Turn) Load(string path, int limit = 0)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var frame = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        int width = frame.PixelWidth, height = frame.PixelHeight, turn = 0;
        try { if (frame.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o) turn = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 }; } catch (NotSupportedException) { }
        file.Position = 0;
        var b = new BitmapImage();
        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; b.StreamSource = file;
        if (limit > 0 && Math.Max(width, height) > limit) { if (width >= height) b.DecodePixelWidth = limit; else b.DecodePixelHeight = limit; } // una foto de 100 MP no ocupa 400 MB
        b.EndInit(); b.Freeze();
        return (b, width, height, turn);
    }

    /// <summary>Lo mismo, ya derecha.</summary>
    public static BitmapSource Upright(string path, int limit = 0)
    {
        var (image, _, _, turn) = Load(path, limit); if (turn == 0) return image;
        var t = new TransformedBitmap(image, new RotateTransform(turn)); t.Freeze(); return t;
    }
}
