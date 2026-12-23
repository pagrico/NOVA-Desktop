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
