using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova.App.Tools;
using Nova.App.Ui;

namespace Nova.Tests;

public class ToolboxAppTests
{
    /// <summary>Izquierda transparente y derecha roja.</summary>
    static string Picture(int w, int h)
    {
        var px = new byte[w * h * 4]; for (int y = 0; y < h; y++) for (int x = w / 2; x < w; x++) { int i = (y * w + x) * 4; px[i + 2] = px[i + 3] = 255; }
        var path = Path.Combine(Path.GetTempPath(), $"nova-{Guid.NewGuid():N}.png"); using var f = File.Create(path); new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)) } }.Save(f); return path;
    }
    static T Sta<T>(Func<T> run) { T r = default!; Exception? bad = null; var t = new Thread(() => { try { r = run(); } catch (Exception ex) { bad = ex; } }); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); return bad is null ? r : throw bad; }
    static byte[] Pixel(BitmapSource s, int x, int y) { var p = new byte[4]; new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0); return p; }

    [Theory, InlineData(".jpg"), InlineData(".png"), InlineData(".tif"), InlineData(".bmp"), InlineData(".ico")]
    public void Convierte_imagenes_con_el_tamano_pedido_y_sin_dejar_restos(string ext)
    {
        var from = Picture(400, 200); var to = Path.ChangeExtension(from, ".hecho" + ext);
        try
        {
            Converter.Image(from, to, 100, 90); Assert.False(File.Exists(to + ".part")); var made = Pictures.Upright(to);
            if (ext == ".ico") { Assert.Equal(5, new IconBitmapDecoder(new Uri(to), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Count); return; }
            Assert.Equal((100, 50), (made.PixelWidth, made.PixelHeight)); var left = Pixel(made, 10, 25); var right = Pixel(made, 90, 25);
            Assert.True(right[2] > 240 && right[1] < 15); if (ext is ".jpg" or ".bmp") Assert.True(left[0] > 240 && left[1] > 240); else Assert.Equal(0, left[3]);
        }
        finally { File.Delete(from); File.Delete(to); }
    }
    [Fact]
    public void Una_imagen_rota_no_deja_archivo()
    { var from = Path.GetTempFileName(); File.WriteAllText(from, "no soy una imagen"); var to = from + ".jpg"; try { Assert.ThrowsAny<Exception>(() => Converter.Image(from, to, 0, 90)); Assert.False(File.Exists(to)); Assert.False(File.Exists(to + ".part")); } finally { File.Delete(from); } }

    [Fact]
    public void Ocultar_borra_de_verdad_lo_que_hay_debajo_y_recortar_mueve_las_notas()
    {
        var (seen, outside, size, moved) = Sta(() =>
        {
            int n = 200; var px = new byte[n * n * 4]; for (int i = 0; i < n * n; i++) px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = (byte)((i % n + i / n) % 2 * 255); var image = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgr32, null, px, n * 4);
            var shot = new Shot(image, [new(MarkKind.Hide, [new(40, 40), new(140, 140)], Colors.Red, 5)]); var flat = shot.Flat(); var cut = shot.Crop(new(20, 30, 100, 90));
            return (Pixel(flat, 90, 91), Pixel(flat, 10, 11), (cut.Image.PixelWidth, cut.Image.PixelHeight), cut.Marks[0].Points[0]);
        });
        Assert.InRange(seen[0], 110, 145); Assert.True(outside[0] is 0 or 255); Assert.Equal((100, 90), size); Assert.Equal(new Point(20, 10), moved);
    }
    [Fact]
    public void Cada_herramienta_tiene_como_abrirse() { Assert.Equal(Toolbox.All.Length, Toolbox.All.Select(t => t.Id).Distinct().Count()); Assert.All(Toolbox.All, t => Assert.True(t.View is null != t.Run is null)); }
}
