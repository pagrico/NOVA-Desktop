using Nova.Core;
using Nova.Core.Quick;
using Xunit;

namespace Nova.Tests;

public class WidgetTests
{
    [Fact]
    public void Cada_monitor_tiene_un_identificador_propio_y_se_encuentra_por_el()
    {
        var all = Nova.App.Shell.Displays.All;
        Assert.Single(all, d => d.Primary); Assert.Equal("", all[0].Key);
        Assert.Equal(all.Count, all.Select(d => d.Key).Distinct().Count());
        // La salida del principal también se identifica por su monitor: ninguna puede llevar el de otra.
        Assert.Equal(all.Count, all.Select(d => Nova.App.Shell.Displays.IdOf(d.Device)).Distinct().Count());
        Assert.All(all, d => Assert.Equal(d.Device, Nova.App.Shell.Displays.Find(d.Key)?.Device));
        TestContext.Current.TestOutputHelper!.WriteLine(string.Join(" | ", all.Select(d => $"{d.Device} {d.Bounds} «{d.Key}»")));
    }

    static void NoOverlap(IReadOnlyList<Cells> all, int cols, int rows)
    {
        for (int i = 0; i < all.Count; i++)
        {
            Assert.True(all[i].Col >= 0 && all[i].Row >= 0 && all[i].Col + all[i].Cols <= cols && all[i].Row + all[i].Rows <= rows, all[i].ToString());
            for (int j = i + 1; j < all.Count; j++) Assert.False(all[i].Overlaps(all[j]), $"{all[i]} pisa {all[j]}");
        }
    }

    [Theory]
    [InlineData(1920)] [InlineData(1080)] [InlineData(2560)] [InlineData(1366)]
    public void La_cuadricula_cabe_y_deja_los_dos_bordes_iguales(double length)
    {
        var f = WidgetGrid.Fit(length, 1000);
        Assert.True(f.X >= 24); Assert.Equal(1, f.Zoom); var last = f.Place(new(f.Cols - 1, 0, 1, 1)); Assert.Equal(f.X, length - last.X - last.Width, 6);
        Assert.Equal(3, WidgetGrid.At(f.X + 3 * WidgetGrid.Step + 40, f.X, f.StepX)); Assert.Equal(4, WidgetGrid.At(f.X + 3 * WidgetGrid.Step + 60, f.X, f.StepX));
    }

    [Theory] // el diseño se hizo a 2560 × 1440; las demás medidas son píxeles entre escala
    [InlineData(2560, 1440)] [InlineData(4096 / 1.75, 2160 / 1.75)] [InlineData(3840 / 3.0, 2160 / 3.0)] [InlineData(3840, 2160)] [InlineData(1920, 1080)] [InlineData(1366, 768)] [InlineData(3440, 1440)] [InlineData(1440, 2560)]
    public void El_mismo_diseno_cabe_entero_y_sin_pisarse_en_cualquier_pantalla(double width, double height)
    {
        Cells[] all = [new(23, 2, 3, 2), new(22, 11, 4, 2), new(0, 10, 6, 3), new(0, 0, 6, 5), new(0, 9, 2, 1), new(2, 9, 2, 1), new(4, 9, 2, 1), new(0, 5, 6, 3), new(0, 8, 2, 1), new(22, 0, 4, 2)];
        var f = WidgetGrid.Fit(width, height, new() { Cols = 26, Rows = 13 }); var placed = all.Select(f.Place).ToList();
        foreach (var p in placed) Assert.True(p.X >= 20 && p.Y >= 20 && p.X + p.Width <= width - 20 && p.Y + p.Height <= height - 20 && p.Width > 20 && p.Height > 20, p.ToString());
        for (int i = 0; i < placed.Count; i++) for (int j = i + 1; j < placed.Count; j++)
        {
            var (a, b) = (placed[i], placed[j]); Assert.False(a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height, $"{all[i]} pisa {all[j]}");
        }
        foreach (var c in all) { var p = f.Place(c); Assert.Equal((c.Col, c.Row), (WidgetGrid.At(p.X, f.X, f.StepX), WidgetGrid.At(p.Y, f.Y, f.StepY))); } // arrastrar en esa pantalla cae en la misma casilla
        if (width == 2560) Assert.Equal(1, f.Zoom);
    }

    [Theory]
    [InlineData(WidgetSide.Right)] [InlineData(WidgetSide.Left)] [InlineData(WidgetSide.Top)]
    public void Ordenar_no_deja_ninguno_encima_de_otro(WidgetSide side)
    {
        var done = WidgetGrid.Arrange([(3, 2), (3, 3), (3, 2), (4, 3), (2, 2), (3, 2)], side, 19, 10);
        NoOverlap(done, 19, 10);
        if (side == WidgetSide.Right) Assert.All(done.Take(3), c => Assert.Equal(19, c.Col + c.Cols));
    }

    [Fact]
    public void El_hueco_mas_cercano_no_pisa_y_sin_hueco_devuelve_el_pedido()
    {
        Cells big = new(0, 0, 4, 4); var c = WidgetGrid.Nearest(new(1, 3, 2, 2), [big], 10, 10);
        Assert.Equal(new(1, 4, 2, 2), c);
        Assert.Equal(new(0, 0, 2, 2), WidgetGrid.Nearest(new(0, 0, 2, 2), [big], 4, 4));
        Assert.Equal(new(2, 0, 2, 4), WidgetGrid.Clamp(new(int.MaxValue, -3, 2, 9), 4, 4));
    }

    [Theory]
    [InlineData("Juegos", "Far Cry 4", @"shell:AppsFolder\uplay://launch/420/0", true)] [InlineData("Juegos", "Far Cry 4 Map Editor", @"shell:AppsFolder\uplay://launch/420/1", false)]
    [InlineData("Juegos", "CloverPit", @"shell:AppsFolder\steam://rungameid/3314790", true)] [InlineData("Juegos", "Steam", "x", true)] [InlineData("Juegos", "Steam Support Center", "http://support.steampowered.com/", false)]
    [InlineData("Juegos", "Minecraft", "Microsoft.MinecraftUWP_8wekyb3d8bbwe!Game", true)] [InlineData("Juegos", "EA Error Reporter", "x", false)]
    [InlineData("Trabajo", "Word", "x", true)] [InlineData("Trabajo", "Word 2021", "x", true)] [InlineData("Trabajo", "WordPad", "x", false)] [InlineData("Multimedia", "Películas y TV", "x", true)] [InlineData("Otro", "Word", "x", false)]
    public void Reconoce_a_que_grupo_va_cada_aplicacion(string group, string name, string path, bool fits) => Assert.Equal(fits, AppGroups.Fits(group, Fuzzy.Fold(name), path));
}
