using Nova.Core;
using Nova.Core.Quick;
using Xunit;

namespace Nova.Tests;

public class WidgetTests
{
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
        var (n, origin) = WidgetGrid.Axis(length);
        Assert.True(origin >= 24); Assert.Equal(origin, length - origin - WidgetGrid.Length(n), 6);
        Assert.Equal(3, WidgetGrid.At(origin + 3 * WidgetGrid.Step + 40, origin)); Assert.Equal(4, WidgetGrid.At(origin + 3 * WidgetGrid.Step + 60, origin));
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
