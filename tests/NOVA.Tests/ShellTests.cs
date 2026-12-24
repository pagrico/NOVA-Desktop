using System.Windows.Media;
using Nova.App.Desktop;
using Nova.App.Shell;
using Nova.App.Ui;

namespace Nova.Tests;

/// <summary>Operaciones reales de Windows sobre carpetas temporales: lo que falle aquí podría costarle archivos al usuario.</summary>
public class ShellTests
{
    [Fact]
    public void Una_imagen_copiada_se_guarda_comprimida_y_vuelve_identica()
    {
        var pixels = new byte[400 * 300 * 4]; for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i % 4 == 3 ? 255 : i / 1600);
        var image = System.Windows.Media.Imaging.BitmapSource.Create(400, 300, 96, 96, PixelFormats.Bgra32, null, pixels, 1600); image.Freeze();
        var png = Nova.App.Quick.ClipboardHistory.Pack(image); var back = Nova.App.Quick.ClipboardHistory.Unpack(png);
        var again = new byte[pixels.Length]; back.CopyPixels(again, 1600, 0);
        Assert.Equal(pixels, again); Assert.True(png.Length < pixels.Length / 10);
    }

    [Fact]
    public async Task El_segundo_pedido_de_un_icono_sale_al_momento()
    {
        var exe = Path.Combine(Environment.SystemDirectory, "notepad.exe"); var first = await Icons.LoadAsync(exe, 64);
        var second = Icons.LoadAsync(exe, 64);
        Assert.NotNull(first); Assert.True(second.IsCompleted); Assert.Same(first, await second);
    }

    [Fact]
    public async Task Copy_keeps_the_original_and_undo_removes_only_the_copy()
    {
        using var t = new TempDir(); var a = t.Write("a.txt", "uno"); Directory.CreateDirectory(t["destino"]);
        var made = await ShellOps.CopyAsync([a], t["destino"]);
        Assert.Equal([t["destino\\a.txt"]], made);
        Assert.Equal("uno", File.ReadAllText(made[0]));
        await ShellOps.UndoAsync();
        Assert.False(File.Exists(made[0]));
        Assert.True(File.Exists(a));
    }

    [Fact]
    public async Task Copy_in_the_same_folder_never_overwrites()
    {
        using var t = new TempDir(); var a = t.Write("a.txt", "uno");
        var made = await ShellOps.CopyAsync([a], t.Path);
        Assert.Single(made); Assert.NotEqual(a, made[0]);
        Assert.Equal(2, Directory.GetFiles(t.Path).Length);
    }

    [Fact]
    public async Task Move_and_undo_return_everything_to_its_place()
    {
        using var t = new TempDir(); var a = t.Write("a.txt", "uno"); t.Write("carpeta\\b.txt", "dos"); Directory.CreateDirectory(t["destino"]);
        var made = await ShellOps.MoveAsync([a, t["carpeta"]], t["destino"]);
        Assert.Equal(2, made.Count); Assert.False(File.Exists(a)); Assert.True(File.Exists(t["destino\\carpeta\\b.txt"]));
        await ShellOps.UndoAsync();
        Assert.Equal("uno", File.ReadAllText(a)); Assert.Equal("dos", File.ReadAllText(t["carpeta\\b.txt"]));
    }

    [Fact]
    public async Task Delete_goes_to_the_recycle_bin_and_undo_restores_it()
    {
        using var t = new TempDir(); var a = t.Write("nova-prueba.txt", "importante");
        await ShellOps.DeleteAsync([a], permanent: false);
        Assert.False(File.Exists(a));
        Assert.Contains(await RecycleBin.ListAsync(), i => i.Name.StartsWith("nova-prueba") && i.OriginalFolder.Equals(t.Path, StringComparison.OrdinalIgnoreCase));
        await ShellOps.UndoAsync();
        Assert.Equal("importante", File.ReadAllText(a));
    }

    [Fact]
    public async Task Rename_and_undo()
    {
        using var t = new TempDir(); var a = t.Write("a.txt");
        Assert.Equal(t["b.txt"], await ShellOps.RenameAsync(a, "b.txt"));
        await ShellOps.UndoAsync();
        Assert.True(File.Exists(a));
    }

    [Fact]
    public async Task Icons_load_from_several_threads_at_once()
    {
        using var t = new TempDir();
        var icons = await Task.WhenAll(Enumerable.Range(0, 24).Select(i => Icons.LoadAsync(t.Write($"f{i}.txt"), 48)));
        Assert.All(icons, Assert.NotNull);
    }

    [Fact]
    public void Every_theme_is_readable()
    {
        static double Lum(Color c) { static double L(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B); }
        static double Contrast(string a, string b) { double x = Lum(Theme.Parse(a)), y = Lum(Theme.Parse(b)); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
        foreach (var t in Theme.All.Where(t => t.Name != "Custom")) { Assert.True(Contrast(t.Text, t.Panel) >= 7, t.Name + " texto"); Assert.True(Contrast(t.Dim, t.Panel) >= 4.5, $"{t.Name} secundario {Contrast(t.Dim, t.Panel):0.00}"); }
    }

    [Fact]
    public void Every_wallpaper_style_renders_at_the_requested_size()
    {
        foreach (var s in Wallpapers.Styles) { var i = Wallpapers.Render(s, 320, 180, 7); Assert.Equal((320, 180), (i.PixelWidth, i.PixelHeight)); }
    }
}
