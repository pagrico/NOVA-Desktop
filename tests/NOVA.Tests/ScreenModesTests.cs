using Nova.Core;
using Xunit;

namespace Nova.Tests;

public class ScreenModesTests
{
    [Fact]
    public void Lee_los_modos_y_solo_las_pantallas_encendidas()
    {
        var r = ScreenModes.Parse("""{"version":4,"lastMode":"m2","modes":[{"id":"m1","name":" Ordenador ","color":"#4f8cff","hotkey":"Ctrl+Alt+1","displays":[{"name":"A","enabled":true,"primary":true,"width":2560,"height":1440,"x":0,"y":0},{"name":"B","enabled":true,"width":1920,"height":1080,"autoPosition":true},{"name":"C","enabled":false}]},{"id":"m2","displays":null}]}""")!.Value;
        Assert.Equal("m2", r.Active); Assert.Equal(["Ordenador", "Sin nombre"], r.Modes.Select(m => m.Name)); Assert.Empty(r.Modes[1].Screens);
        Assert.Equal([new("A", true, 0, 0, 2560, 1440), new("B", false, 2560, 0, 1920, 1080)], r.Modes[0].Screens);
    }

    [Theory] [InlineData("")] [InlineData("{\"modes\":[{\"id\":\"m1\"")] [InlineData("[]")]
    public void Un_archivo_a_medias_no_vale(string json) => Assert.Null(ScreenModes.Parse(json));

    [Theory] [InlineData("a\\\" --otra")] [InlineData("a b")] [InlineData("")] [InlineData("m1\\nx")]
    public void Descarta_identificadores_que_no_genera_Lanzadera(string id) => Assert.Empty(ScreenModes.Parse($$"""{"modes":[{"id":"{{id}}","name":"x"}]}""")!.Value.Modes);
}

public class ModeTilesTests
{
    [Theory] // el sitio útil de un widget de 4x2, 2x4, 6x1, 1x4, 2x2 y 4x4 casillas
    [InlineData(336, 120, 3, 3, false, true)] [InlineData(144, 340, 3, 1, false, true)] [InlineData(528, 52, 3, 3, true, true)] [InlineData(48, 340, 3, 1, false, false)] [InlineData(144, 120, 1, 1, false, true)] [InlineData(336, 312, 4, 2, false, true)]
    public void Se_adapta_a_la_forma(double width, double height, int count, int columns, bool wide, bool names)
    {
        var t = ModeTiles.Fit(width, height, count, true); int rows = (count + t.Columns - 1) / t.Columns;
        Assert.Equal((columns, wide, names), (t.Columns, t.Wide, t.Names)); Assert.True(t.Columns * t.Width + (t.Columns - 1) * ModeTiles.Gap <= width && rows * t.Height + (rows - 1) * ModeTiles.Gap <= height);
    }
}
