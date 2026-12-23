using System.IO.Compression;
using System.Text;
using Nova.Core.Archives;

namespace Nova.Tests;

public class ArchiveTests
{
    [Theory, InlineData("a.zip"), InlineData("a.tar.gz"), InlineData("a.7z")]
    public void Create_list_and_extract_round_trip(string name)
    {
        using var t = new TempDir();
        var big = string.Concat(Enumerable.Range(0, 40000).Select(i => i.ToString()));
        t.Write(@"src\uno.txt", "hola ñ"); t.Write(@"src\sub\dos.txt", big); Directory.CreateDirectory(t[@"src\vacia"]);
        ArchiveService.Create(t[name], [t["src"]]);

        var items = ArchiveService.List(t[name]);
        Assert.Contains(items, i => i.Key.TrimStart('.', '/') == "src/sub/dos.txt" && i.Size == big.Length);

        var r = ArchiveService.Extract(t[name], t["out"]);
        Assert.Equal(2, r.Files); Assert.Empty(r.Damaged); Assert.Empty(r.Skipped);
        Assert.Equal("hola ñ", File.ReadAllText(t[@"out\src\uno.txt"]));
        Assert.Equal(big, File.ReadAllText(t[@"out\src\sub\dos.txt"]));
        Assert.True(Directory.Exists(t[@"out\src\vacia"]));
        Assert.Empty(Directory.GetFiles(t.Path, ".nova-*"));
    }

    [Fact]
    public void Folders_that_the_archive_does_not_declare_still_appear()
    {
        using var t = new TempDir();
        Zip(t["a.zip"], ("fotos/verano/a.txt", "aaaa"), ("raiz.txt", "r"));
        var items = ArchiveService.List(t["a.zip"]);
        var root = ArchiveService.Children(t["a.zip"], items, "");
        Assert.Equal(["fotos", "raiz.txt"], root.Select(e => e.Name));
        Assert.Equal(4, root[0].Size);
        Assert.Equal("a.txt", Assert.Single(ArchiveService.Children(t["a.zip"], items, "fotos/verano")).Name);
        Assert.True(ArchivePath.TrySplit(t[@"a.zip\fotos\verano"], out var archive, out var inner));
        Assert.Equal((t["a.zip"], "fotos/verano"), (archive, inner));
    }

    [Fact]
    public void Extracting_one_folder_drops_the_parent_path()
    {
        using var t = new TempDir();
        Zip(t["a.zip"], ("a/b/c/1.txt", "1"), ("a/b/2.txt", "2"), ("a/bx/3.txt", "3"));
        var r = ArchiveService.Extract(t["a.zip"], t["out"], ["a/b"], "a");
        Assert.Equal(2, r.Files);
        Assert.True(File.Exists(t[@"out\b\c\1.txt"]));
    }

    [Theory]
    [InlineData("../fuera.txt"), InlineData("a/../../fuera.txt"), InlineData(@"..\fuera.txt"), InlineData("/abs.txt"), InlineData("C:/abs.txt"), InlineData("x.txt:oculto"), InlineData("CON"), InlineData("nul.txt"), InlineData("a/COM1 .log"), InlineData("...")]
    public void Malicious_paths_are_never_written(string key)
    {
        using var t = new TempDir();
        Assert.Null(ArchivePath.SafeTarget(t["out"], key));
        Zip(t["a.zip"], (key, "malo"), ("bueno.txt", "ok"));
        var r = ArchiveService.Extract(t["a.zip"], t["out"]);
        Assert.Equal(1, r.Files);
        Assert.Single(r.Skipped);
        Assert.Equal([t["a.zip"], t[@"out\bueno.txt"]], Directory.GetFiles(t.Path, "*", SearchOption.AllDirectories).Order());
    }

    [Fact]
    public void Zip_bomb_is_stopped_and_leaves_nothing_behind()
    {
        using var t = new TempDir();
        using (var zip = ZipFile.Open(t["bomba.zip"], ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("ceros.bin").Open())
        {
            var zeros = new byte[1 << 20];
            for (int i = 0; i < 260; i++) s.Write(zeros);
        }
        Assert.Throws<ArchiveBombException>(() => ArchiveService.Extract(t["bomba.zip"], t["out"]));
        Assert.Empty(Directory.GetFiles(t["out"]));
    }

    [Fact]
    public void Damaged_content_is_reported()
    {
        using var t = new TempDir();
        using (var zip = ZipFile.Open(t["a.zip"], ZipArchiveMode.Create))
        using (var s = new StreamWriter(zip.CreateEntry("a.txt", CompressionLevel.NoCompression).Open())) s.Write("CONTENIDO-ORIGINAL");
        var bytes = File.ReadAllBytes(t["a.zip"]);
        bytes[bytes.AsSpan().IndexOf("ORIGINAL"u8)] ^= 0xFF;
        File.WriteAllBytes(t["a.zip"], bytes);
        Assert.Equal(["a.txt"], ArchiveService.Extract(t["a.zip"], t["out"]).Damaged);

        File.WriteAllText(t["basura.zip"], "esto no es un zip");
        Assert.Throws<InvalidDataException>(() => ArchiveService.List(t["basura.zip"]));
    }

    [Fact]
    public void Existing_files_are_not_overwritten()
    {
        using var t = new TempDir();
        Zip(t["a.zip"], ("a.txt", "nuevo")); t.Write(@"out\a.txt", "mío");
        ArchiveService.Extract(t["a.zip"], t["out"]);
        Assert.Equal("mío", File.ReadAllText(t[@"out\a.txt"]));
        Assert.Equal("nuevo", File.ReadAllText(t[@"out\a (2).txt"]));
    }

    [Fact]
    public void Internet_mark_reaches_extracted_files()
    {
        using var t = new TempDir();
        Zip(t["a.zip"], ("setup.exe", "x"));
        File.WriteAllText(t["a.zip"] + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
        ArchiveService.Extract(t["a.zip"], t["out"]);
        Assert.Contains("ZoneId=3", File.ReadAllText(t[@"out\setup.exe"] + ":Zone.Identifier"));
    }

    [Fact]
    public void Update_adds_replaces_and_removes()
    {
        using var t = new TempDir();
        Zip(t["a.zip"], ("d/viejo.txt", "v"), ("d/queda.txt", "q"), ("otro.txt", "o"));
        ArchiveService.UpdateZip(t["a.zip"], [t.Write("queda.txt", "q2"), t.Write("nuevo.txt", "n")], ["d/viejo.txt", "otro.txt"], "d");
        ArchiveService.Extract(t["a.zip"], t["out"]);
        Assert.Equal([t[@"out\d\nuevo.txt"], t[@"out\d\queda.txt"]], Directory.GetFiles(t["out"], "*", SearchOption.AllDirectories).Order());
        Assert.Equal("q2", File.ReadAllText(t[@"out\d\queda.txt"]));
    }

    [Fact]
    public void Single_gz_and_rar_open()
    {
        using var t = new TempDir();
        using (var gz = new GZipStream(File.Create(t["nota.txt.gz"]), CompressionMode.Compress)) gz.Write("hola"u8);
        Assert.Equal("nota.txt", Assert.Single(ArchiveService.List(t["nota.txt.gz"])).Key);
        Assert.Equal("hola", File.ReadAllText(ArchiveService.ExtractToTemp(t["nota.txt.gz"], "nota.txt")));

        File.WriteAllBytes(t["a.rar"], StoredRar("dir\\hola.txt", "hola rar"u8));
        Assert.Equal("dir/hola.txt", Assert.Single(ArchiveService.List(t["a.rar"])).Key);
        ArchiveService.Extract(t["a.rar"], t["out"]);
        Assert.Equal("hola rar", File.ReadAllText(t[@"out\dir\hola.txt"]));
    }

    static void Zip(string path, params (string Key, string Text)[] entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (key, text) in entries) { using var w = new StreamWriter(zip.CreateEntry(key).Open()); w.Write(text); }
    }

    /// <summary>RAR 4 mínimo sin compresión, escrito a mano: no existe un creador libre de RAR.</summary>
    static byte[] StoredRar(string name, ReadOnlySpan<byte> data)
    {
        static uint Crc(ReadOnlySpan<byte> d) { uint c = ~0u; foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; } return ~c; }
        static byte[] Block(byte[] body) => [.. BitConverter.GetBytes((ushort)Crc(body)), .. body];
        var n = Encoding.ASCII.GetBytes(name);
        byte[] file = [0x74, 0x00, 0x80, .. BitConverter.GetBytes((ushort)(32 + n.Length)), .. BitConverter.GetBytes(data.Length), .. BitConverter.GetBytes(data.Length), 2,
            .. BitConverter.GetBytes(Crc(data)), 0, 0, 0x21, 0x5A, 20, 0x30, .. BitConverter.GetBytes((ushort)n.Length), 0x20, 0, 0, 0, .. n];
        return [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00, .. Block([0x73, 0, 0, 13, 0, 0, 0, 0, 0, 0, 0]), .. Block(file), .. data, .. Block([0x7B, 0, 0x40, 7, 0])];
    }
}
