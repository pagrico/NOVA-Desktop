using Nova.Core;

namespace Nova.Tests;

public class ClipTests
{
    static readonly string Token = "gh" + "p_" + new string('a', 36); // partido: que nadie lo tome por una clave de verdad

    [Theory, InlineData("4111 1111 1111 1111", true), InlineData("4111-1111-1111-1112", false), InlineData("pago con 5555555555554444 mañana", true), InlineData("ES91 2100 0418 4502 0005 1332", true), InlineData("ES91 2100 0418 4502 0005 1333", false),
        InlineData("0000 0000 0000 0000", false), InlineData("llámame al 612 345 678", false), InlineData("1234567.891234567", false), InlineData("factura 2025-0001", false), InlineData("-----BEGIN RSA PRIVATE KEY-----\nabc", true)]
    public void Reconoce_lo_que_no_debe_guardarse(string text, bool sensitive) => Assert.Equal(sensitive, ClipText.IsSensitive(text));
    [Fact] public void Reconoce_las_claves_de_servicios() => Assert.True(ClipText.IsSensitive("token: " + Token));

    [Theory, InlineData("https://github.com/x", ClipKind.Link), InlineData("mira https://github.com", ClipKind.Text), InlineData("#7C8CFF", ClipKind.Color), InlineData("#fff", ClipKind.Color), InlineData("rgb(1, 2, 300)", ClipKind.Text), InlineData("rgb(1, 2, 30)", ClipKind.Color), InlineData("#hola", ClipKind.Text)]
    public void Distingue_enlaces_y_colores(string text, ClipKind kind) => Assert.Equal(kind, ClipText.KindOf(text));
    [Fact] public void Lee_colores_cortos() => Assert.Equal(((byte)255, (byte)0, (byte)170), ClipText.ColorOf("#f0a"));

    [Fact]
    public void Caduca_lo_viejo_y_respeta_lo_fijado_y_lo_clasificado()
    {
        var now = new DateTime(2026, 1, 10, 12, 0, 0); var s = new ClipSettings { Hours = 2, Max = 2 };
        List<Clip> clips = [new() { Text = "a", When = now }, new() { Text = "b", When = now.AddHours(-1) }, new() { Text = "c", When = now.AddHours(-1) }, new() { Text = "viejo", When = now.AddHours(-3) }, new() { Text = "fijado", When = now.AddDays(-30), Pinned = true }, new() { Text = "grupo", When = now.AddDays(-30), Group = "Trabajo" }];
        Assert.True(s.Prune(clips, now)); Assert.Equal(["a", "b", "fijado", "grupo"], clips.Select(c => c.Text)); Assert.False(s.Prune(clips, now));
    }
}
