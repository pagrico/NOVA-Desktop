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

/// <summary>Una foto que se amplía con la rueda o con doble clic y se arrastra.</summary>
sealed class ZoomPicture : System.Windows.Controls.Border
{
    readonly System.Windows.Controls.Image picture = new() { StretchDirection = System.Windows.Controls.StretchDirection.DownOnly }; readonly ScaleTransform scale = new(); readonly RotateTransform turn = new(); readonly TranslateTransform move = new(); System.Windows.Point? from;
    public bool Zoomed => scale.ScaleX > 1;

    public ZoomPicture()
    {
        Background = Brushes.Transparent; ClipToBounds = true; Child = picture; RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        picture.LayoutTransform = turn; picture.RenderTransformOrigin = new(0.5, 0.5); picture.RenderTransform = new TransformGroup { Children = { scale, move } };
        MouseWheel += (_, e) => { Zoom(e.Delta > 0 ? 1.2 : 1 / 1.2); e.Handled = true; };
        MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { Zoom(Zoomed ? 0 : 2.5); return; } if (Zoomed) { from = e.GetPosition(this) - new System.Windows.Vector(move.X, move.Y); CaptureMouse(); } };
        MouseMove += (_, e) => { if (from is { } f) { var p = e.GetPosition(this); move.X = p.X - f.X; move.Y = p.Y - f.Y; } };
        MouseLeftButtonUp += (_, _) => { from = null; ReleaseMouseCapture(); };
    }
    public void Show(ImageSource? image, int turned) { picture.Source = image; turn.Angle = turned; Zoom(0); }
    public void Turn() => turn.Angle = (turn.Angle + 90) % 360;
    /// <param name="by">Por cuánto; 0 la deja entera.</param>
    public void Zoom(double by) { scale.ScaleX = scale.ScaleY = Math.Clamp(scale.ScaleX * by, 1, 12); if (!Zoomed) move.X = move.Y = 0; }
}
