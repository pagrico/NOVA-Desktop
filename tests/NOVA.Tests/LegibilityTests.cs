using Nova.Core;
using Xunit;

namespace Nova.Tests;

public class LegibilityTests
{
    [Theory] [InlineData(0, 0, 0, true)] [InlineData(74, 102, 142, true)] [InlineData(143, 169, 200, false)] [InlineData(255, 255, 255, false)]
    public void Elige_el_texto_que_se_lee(byte r, byte g, byte b, bool light) => Assert.Equal(light, Legibility.LightText(Legibility.Luminance(r, g, b)));

    [Fact]
    public void Localiza_el_trozo_de_imagen_que_hay_debajo()
    {
        Assert.Equal((0.5, 0, 1, 0.5), Legibility.Under(3840, 2160, 1920, 1080, 960, 0, 960, 540));
        var u = Legibility.Under(1000, 1000, 2000, 1000, 0, 0, 2000, 1000); // cuadrada en pantalla ancha: se recorta por arriba y por abajo
        Assert.Equal((0, 0.25, 1, 0.75), u);
    }

    [Theory]
    [InlineData(510, 3, 52, 0, false, 3, 170, 52)] [InlineData(510, 0, 38, 0, true, 7, 72, 38)] [InlineData(510, 3, 52, 10, false, 3, 62, 52)] [InlineData(300, 10, 52, 0, false, 10, 30, 18)] [InlineData(100, 3, 52, 40, false, 3, 33, 21)] [InlineData(510, 0, 52, 1, false, 9, 53, 52)]
    public void Reparte_las_columnas(double width, int perRow, double icon, double gap, bool names, int columns, double each, double size) => Assert.Equal((columns, each, size), AppGroups.Columns(width, perRow, icon, gap, names));
}
