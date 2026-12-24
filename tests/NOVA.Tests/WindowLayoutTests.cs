using System.Drawing;
using Nova.Core;

namespace Nova.Tests;

public class WindowLayoutTests
{
    static double Area(WindowLayout l) => l.Zones.Sum(z => z.W * z.H);
    static WindowLayout Copy(int preset) => new() { Zones = [.. WindowLayout.Presets[preset].Zones] };

    [Theory, InlineData(1920, 1080, 0), InlineData(3440, 1440, 8), InlineData(1367, 911, 13)]
    public void Cada_diseno_llena_el_monitor_sin_solapes(int w, int h, int gap)
    {
        var area = new Rectangle(-300, 40, w, h);
        foreach (var l in WindowLayout.Presets)
        {
            Assert.Equal(1, Area(l), 6); var r = l.Zones.Select(z => z.In(area, gap)).ToList();
            foreach (var a in r) { Assert.True(area.Contains(a)); Assert.DoesNotContain(r, b => b != a && b.IntersectsWith(a)); }
            Assert.Equal(area.Left + gap, r.Min(x => x.Left)); Assert.Equal(area.Right - gap, r.Max(x => x.Right)); Assert.Equal(area.Bottom - gap, r.Max(x => x.Bottom));
        }
        var half = WindowLayout.Presets[0].Zones; Assert.Equal(gap, half[1].In(area, gap).Left - half[0].In(area, gap).Right);
    }

    [Fact]
    public void Dividir_y_quitar_dejan_el_monitor_lleno()
    {
        var l = Copy(0); Assert.True(l.Split(0, vertical: false)); Assert.Equal(3, l.Zones.Count); Assert.Equal(1, Area(l), 6);
        Assert.True(l.Remove(2)); Assert.Equal(2, l.Zones.Count); Assert.Equal(1, Area(l), 6); // la de la derecha se reparte entre las dos de la izquierda
        Assert.All(l.Zones, z => Assert.Equal(1, z.W, 6));
        Assert.True(l.Remove(0)); Assert.Equal(new Zone(0, 0, 1, 1), l.Zones.Single()); Assert.False(l.Remove(0));
    }

    [Fact]
    public void No_se_puede_dividir_mas_de_la_cuenta()
    {
        var l = Copy(0); while (l.Split(0, true)) { }
        Assert.All(l.Zones, z => Assert.True(z.W >= WindowLayout.Least - 0.001));
    }

    [Fact]
    public void Arrastrar_una_linea_mueve_las_zonas_de_los_dos_lados()
    {
        var l = Copy(2); Assert.Equal(0.7, l.MoveLine(true, 0.5, 0.7), 6); Assert.Equal(1, Area(l), 6); Assert.Equal(2, l.Zones.Count(z => Math.Abs(z.X - 0.7) < 0.001));
        Assert.Equal(0.9, l.MoveLine(true, 0.7, 2), 6); Assert.Equal(1, Area(l), 6); // no deja ninguna más estrecha del mínimo
        Assert.Equal(2, l.Lines().Count());
    }

    [Fact]
    public void Una_ventana_vuelve_al_mismo_sitio()
    {
        var area = new Rectangle(1920, 0, 2560, 1400); var window = new Rectangle(2000, 100, 900, 700);
        Assert.Equal(window, Zone.Of(window, area).In(area));
    }

    [Fact]
    public void Los_ajustes_de_ventanas_se_guardan_y_se_leen()
    {
        var s = new Settings(); s.Windows.Layouts.Add(new() { Name = "Mío", Zones = [new(0, 0, 0.3, 1), new(0.3, 0, 0.7, 1)] }); s.Windows.Active[""] = "Mío";
        s.Windows.Profiles.Add(new() { Name = "Trabajo", Windows = [new() { Launch = "x.exe", Place = new() { Area = new(0.1, 0.2, 0.3, 0.4), Maximized = true } }] });
        var back = SettingsStore.Clone(s).Windows;
        Assert.Equal(0.7, back.For("").Zones[1].W); Assert.Equal(new Zone(0.1, 0.2, 0.3, 0.4), back.Profiles[0].Windows[0].Place.Area); Assert.Equal("Mitades", back.For("otro").Name);
    }
}
