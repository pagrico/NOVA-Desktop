using System.Text;
using Nova.Core.Tools;

namespace Nova.Tests;

public class ToolboxTests
{
    [Theory, InlineData("10 km en millas", 6.213711922), InlineData("72 f a c", 22.222222222), InlineData("0 °C to K", 273.15), InlineData("-40 c en f", -40), InlineData("1,5 GB en MB", 1536), InlineData("100 Mb a MB", 11.920928955), InlineData("2 horas en min", 120), InlineData("6 pies en cm", 182.88), InlineData("1 kilo en libras", 2.204622622)]
    public void Convierte_unidades_escritas(string text, double result) => Assert.Equal(result, Units.Parse(text)!.Value.Result, 6);
    [Theory, InlineData("10 km en litros"), InlineData("viaje a madrid"), InlineData("informe 2025 en pdf")]
    public void No_ve_unidades_donde_no_las_hay(string text) => Assert.Null(Units.Parse(text));
    [Fact]
    public void Ida_y_vuelta_entre_todas_las_unidades()
    { foreach (var g in Units.All) foreach (var a in g.Units) foreach (var b in g.Units) Assert.Equal(12.5, Units.Convert(Units.Convert(12.5, a, b), b, a), 6); Assert.Equal((0.3).ToString(), Units.Show(0.1 + 0.2)); }

    static string Op(string name, string text) => TextOps.All.Single(o => o.Name == name).Run(text);
    [Fact]
    public void Transforma_textos()
    {
        Assert.Equal("a b\r\nc", Op("Quitar espacios sobrantes", "  a   b \r\n\tc")); Assert.Equal("b\na", Op("Quitar líneas repetidas", "b\na\nb")); Assert.Equal("cancion en España", Op("Quitar acentos", "canción en España"));
        Assert.Equal("Hola mundo. ¿Qué tal?", Op("Como en una frase", "HOLA MUNDO. ¿QUÉ TAL?")); Assert.Equal("ñandú €", Op("De Base64", Op("A Base64", "ñandú €"))); Assert.Equal("Uno\nDos & tres", Op("Quitar etiquetas HTML", "<p>Uno</p><b>Dos</b> &amp; tres"));
        Assert.Equal((11, 3, 2), TextOps.Count("uno dos\ntr3")); Assert.Throws<FormatException>(() => Op("De Base64", "¡no!"));
    }

    [Fact]
    public void Valida_JSON_y_dice_donde_falla()
    {
        Assert.Equal("{\"a\":1.50,\"b\":[true]}", TextOps.Json("{ \"b\": [true], \"a\": 1.50 }", false, sort: true).Text);
        var (text, error, line, column) = TextOps.Json("{\n  \"año\": 1,\n  \"ñu\": x\n}", true); Assert.Null(text); Assert.NotNull(error); Assert.Equal((3, 9), (line, column));
        Assert.Equal("Sobra una coma antes de cerrar.", TextOps.Json("[1,]", true).Error);
    }

    [Fact]
    public void Las_claves_llevan_de_todo_y_nada_confuso()
    { for (int i = 0; i < 200; i++) { var p = Passwords.Make(8, true, true, true, true); Assert.Equal(8, p.Length); Assert.Contains(p, char.IsUpper); Assert.Contains(p, char.IsLower); Assert.Contains(p, char.IsDigit); Assert.Contains(p, c => !char.IsLetterOrDigit(c)); Assert.DoesNotContain(p, "Il1O0o|".Contains); } Assert.Equal(94, Passwords.Bits(20, false, false, false, false)); }

    [Fact]
    public void El_comparador_conserva_los_dos_textos_y_encuentra_lo_maximo_en_comun()
    {
        var r = new Random(7);
        for (int n = 0; n < 300; n++)
        {
            string[] Some() => [.. Enumerable.Range(0, r.Next(1, 25)).Select(_ => ((char)('a' + r.Next(5))).ToString())]; string[] a = Some(), b = Some(); var rows = TextDiff.Compare(string.Join("\n", a), string.Join("\r\n", b));
            Assert.Equal(a, rows.Where(x => x.LeftNumber > 0).Select(x => x.Left)); Assert.Equal(b, rows.Where(x => x.RightNumber > 0).Select(x => x.Right)); Assert.All(rows.Where(x => x.Kind == DiffKind.Same), x => Assert.Equal(x.Left, x.Right));
            var best = new int[a.Length + 1, b.Length + 1]; for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) best[i, j] = a[i - 1] == b[j - 1] ? best[i - 1, j - 1] + 1 : Math.Max(best[i - 1, j], best[i, j - 1]);
            Assert.Equal(best[a.Length, b.Length], rows.Count(x => x.Kind == DiffKind.Same));
        }
        Assert.Equal((3, 3, 4), new DiffRow(DiffKind.Changed, 1, "hol1a", 1, "hol-1a").Middle());
        Assert.All(TextDiff.Compare("Hola  Mundo", "hola mundo", true, true), x => Assert.Equal(DiffKind.Same, x.Kind));
    }

    [Theory, InlineData("utf-8", true), InlineData("utf-8", false), InlineData("utf-16", false), InlineData("utf-16BE", true)]
    public void El_visor_lee_las_mismas_lineas_que_hay(string name, bool crlf)
    {
        var path = Path.GetTempFileName(); var r = new Random(3); var encoding = Encoding.GetEncoding(name); var lines = Enumerable.Range(0, 5000).Select(i => $"línea {i} Ċ਍ {new string('ñ', r.Next(300))}").ToArray(); // esas letras llevan el byte del salto de línea
        try
        {
            File.WriteAllText(path, string.Join(crlf ? "\r\n" : "\n", lines) + "\n", encoding); using var f = new LineFile(path); f.Scan(default);
            Assert.Equal(5000, f.Count); for (int i = 0; i < 5000; i += 37) Assert.Equal(lines[i], f[i]); Assert.Equal(lines[4999], f[4999]); Assert.Equal([1234], f.Find(l => l.StartsWith("línea 1234 "), 10, default));
            File.AppendAllText(path, "nueva 1\nnueva 2", encoding.GetPreamble().Length > 0 && name != "utf-8" ? encoding : new UTF8Encoding(false)); f.Scan(default); Assert.Equal(5002, f.Count); Assert.Equal("nueva 2", f[5001]); Assert.Equal("nueva 1", f[5000]);
        }
        finally { File.Delete(path); }
    }

    [Theory, InlineData("https://github.com/pagrico/NOVA-Desktop"), InlineData("Ñandú, camión y 日本 €")]
    public void Un_QR_se_lee_igual_que_se_escribio(string text)
    {
        var cells = QrCodes.Make(text)!; int n = cells.GetLength(0), k = 6; var px = new byte[n * k * n * k * 4];
        for (int y = 0; y < n * k; y++) for (int x = 0; x < n * k; x++) for (int c = 0; c < 4; c++) px[(y * n * k + x) * 4 + c] = (byte)(c == 3 || !cells[x / k, y / k] ? 255 : 0);
        Assert.Equal([text], QrCodes.Read(px, n * k, n * k)); Assert.Null(QrCodes.Make(new string('x', 5000)));
        Assert.Equal(@"WIFI:T:WPA;S:Casa\;1;P:a\:b;;", QrCodes.Wifi("Casa;1", "a:b", false)); Assert.Empty(QrCodes.Read(new byte[400], 10, 10));
    }
}
