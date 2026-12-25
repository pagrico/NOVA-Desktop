using Nova.Core;

namespace Nova.Tests;

public sealed class InboxTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("nova-buzon").FullName; readonly Dictionary<string, (long, DateTime)> seen = [];
    string In => Path.Combine(root, "nube"); string To => Path.Combine(root, "equipo");
    public InboxTests() => Directory.CreateDirectory(In);
    public void Dispose() => Directory.Delete(root, true);
    string Put(string name, string text = "hola") { var p = Path.Combine(In, name); File.WriteAllText(p, text); return p; }
    string[] Ready() => [.. Inbox.Ready(In, seen).Select(p => Path.GetFileName(p)!)];

    [Fact]
    public void Espera_a_que_termine_de_subir()
    { var f = Put("foto.jpg"); Assert.Empty(Ready()); File.AppendAllText(f, " y más"); Assert.Empty(Ready()); Assert.Equal(["foto.jpg"], Ready()); }

    [Fact]
    public void Deja_lo_que_no_es_un_archivo_de_verdad()
    { foreach (var n in new[] { "informe.gdoc", "desktop.tmp", ".oculto", "~$carta.docx", "carta.docx" }) Put(n); File.SetAttributes(Put("desktop.ini"), FileAttributes.Hidden | FileAttributes.System); Ready(); Assert.Equal(["carta.docx"], Ready()); }

    [Fact]
    public void Lo_trae_entero_sin_pisar_nada()
    {
        Directory.CreateDirectory(To); File.WriteAllText(Path.Combine(To, "foto.jpg"), "la de antes"); var f = Put("foto.jpg", "la nueva"); var when = new DateTime(2024, 5, 1, 10, 0, 0, DateTimeKind.Utc); File.SetLastWriteTimeUtc(f, when);
        var made = Inbox.Take(f, To); Assert.Equal("foto (2).jpg", Path.GetFileName(made)); Assert.Equal("la nueva", File.ReadAllText(made)); Assert.Equal(when, File.GetLastWriteTimeUtc(made)); Assert.False(File.Exists(f)); Assert.Equal("la de antes", File.ReadAllText(Path.Combine(To, "foto.jpg"))); Assert.Equal(2, Directory.GetFiles(To).Length);
    }

    [Fact]
    public void Si_no_puede_leerlo_o_borrarlo_no_pierde_ni_repite_nada()
    {
        var f = Put("foto.jpg"); using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.ThrowsAny<IOException>(() => Inbox.Take(f, To)); Assert.True(File.Exists(f)); Assert.Empty(Directory.GetFiles(To));
        File.SetAttributes(f, FileAttributes.ReadOnly); Assert.ThrowsAny<UnauthorizedAccessException>(() => Inbox.Take(f, To)); Assert.True(File.Exists(f)); Assert.Empty(Directory.GetFiles(To)); File.SetAttributes(f, FileAttributes.Normal);
    }

    [Fact]
    public void No_se_guarda_en_el_propio_buzon() { Assert.True(Inbox.Overlaps(In, In.ToUpperInvariant() + "\\")); Assert.False(Inbox.Overlaps(In, To)); }
}
