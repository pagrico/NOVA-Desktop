using System.IO;
using Nova.Core;
using Xunit;

namespace Nova.Tests;

public class WallpaperTests
{
    static readonly string[] All = ["A", "B", "C"];
    static string Seen(WallpaperSettings w) => string.Join(" ", All.Select(m => w.For(m).Style));

    [Fact]
    public void Cambiar_un_monitor_no_toca_los_demas()
    {
        var w = new WallpaperSettings { Mode = WallpaperMode.Generated, Style = "x", DifferentPerMonitor = true };
        w.Edit("B", "A", All).Style = "b"; Assert.Equal("x b x", Seen(w));
        w.Edit("A", "A", All).Style = "a"; Assert.Equal("a b x", Seen(w));
        w.Edit("C", "C", All).Style = "c"; Assert.Equal("a b c", Seen(w)); // otro monitor pasa a ser el principal
        w.DifferentPerMonitor = false; Assert.Equal("c c c", Seen(w));
        w.Edit("B", "A", All).Style = "todos"; Assert.Equal("todos todos todos", Seen(w));
        w.DifferentPerMonitor = true; Assert.Equal("a b todos", Seen(w)); // al volver a separarlos, cada uno recupera el suyo
    }

    [Fact]
    public void Los_ajustes_de_antes_siguen_valiendo()
    {
        using var dir = new TempDir(); var file = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(file, """{ "Look": { "Wallpaper": { "Mode": "Folder", "Path": "D:\\fotos", "Style": "Aurora", "RotateMinutes": 60, "DifferentPerMonitor": true } } }""");
        var w = SettingsStore.Load(file).Look.Wallpaper; Assert.Equal((WallpaperMode.Folder, @"D:\fotos", 60), (w.For("A").Mode, w.For("A").Path, w.RotateMinutes));
        w.Edit("B", "A", All).Path = "otra"; var copy = SettingsStore.Clone(w); Assert.Equal("otra", copy.For("B").Path); Assert.Equal(@"D:\fotos", copy.For("A").Path);
    }
}
