using System.Diagnostics;
using Nova.Core;
using Nova.Core.Files;
using Nova.Core.Quick;
using Nova.Core.Tools;

namespace Nova.Tests;

public class ToolTests
{
    static FileEntry F(string name, long size = 100, int daysOld = 0) => new(@"C:\x\" + name, name, false, size, DateTime.Now.AddDays(-daysOld), 0);

    [Theory]
    [InlineData("informe", "Informe final.pdf", true), InlineData("camion", "Camión.jpg", true), InlineData("*.pdf", "a.pdf", true), InlineData("*.pdf", "a.pdfx", false)]
    [InlineData("informe ext:docx,pdf", "Informe.pdf", true), InlineData("informe ext:docx", "Informe.pdf", false), InlineData("tipo:imagenes", "a.webp", true), InlineData("type:video", "a.webp", false)]
    [InlineData("size:>50b", "a", true), InlineData("size:<50b", "a", false), InlineData("date:1d", "a", true), InlineData("fecha:<2020-01-01", "a", false), InlineData("\"final 2\"", "x final 2.txt", true)]
    public void Search_filters(string query, string name, bool expected) => Assert.Equal(expected, SearchQuery.Parse(query).Matches(F(name)));

    [Theory, InlineData("size:grande"), InlineData("date:ayer"), InlineData("type:zzz")]
    public void Bad_filters_explain_themselves(string query) => Assert.Throws<FormatException>(() => SearchQuery.Parse(query));

    [Fact]
    public async Task Search_walks_subfolders_and_reads_content()
    {
        using var t = new TempDir();
        t.Write(@"a\b\c\diana.txt", "una AGUJA aquí"); t.Write(@"a\diana.md", "nada"); t.Write("otro.txt");
        var found = new System.Collections.Concurrent.ConcurrentBag<string>();
        await FileSearch.RunAsync([t.Path], SearchQuery.Parse("diana"), false, e => found.Add(e.Name), default);
        Assert.Equal(2, found.Count);
        found.Clear();
        await FileSearch.RunAsync([t.Path], SearchQuery.Parse("content:aguja"), false, e => found.Add(e.Name), default);
        Assert.Equal(["diana.txt"], found);
    }

    [Theory]
    [InlineData("2+3*4", 14), InlineData("(2+3)*4", 20), InlineData("-2^2", -4), InlineData("2^-1", 0.5), InlineData("15% de 200", 30), InlineData("1,5+0.5", 2), InlineData("sqrt(16)", 4), InlineData("=10/4", 2.5), InlineData("2^3^2", 512)]
    public void Calculator_works(string text, double expected) { Assert.True(Calculator.TryEvaluate(text, out var v)); Assert.Equal(expected, v, 9); }

    [Theory, InlineData("hola"), InlineData("2+"), InlineData("1/0"), InlineData("(2"), InlineData("7zip"), InlineData("")]
    public void Calculator_rejects(string text) => Assert.False(Calculator.TryEvaluate(text, out _));

    [Fact]
    public void Calculator_survives_deep_nesting() => Assert.False(Calculator.TryEvaluate(new string('(', 100000) + "1", out _));

    [Theory] [InlineData("Euro Truck Simulator 2", "TRUCK eu", true)] [InlineData("Pokémon", "poke", true)] [InlineData("Far Cry 4", "far 5", false)] [InlineData("Steam", "  ", true)]
    public void Busca_por_palabras_sueltas(string name, string query, bool found) => Assert.Equal(found, Nova.Core.Quick.Fuzzy.HasWords(name, query));

    [Theory, InlineData("Photoshop", "potoshop", true), InlineData("Google Chrome", "chorme", true), InlineData("Spotify", "spotfy", true), InlineData("Visual Studio Code", "studoi", true), InlineData("Calculadora", "calculaodra", true), InlineData("Spotify", "steam", false), InlineData("Discord", "disc", true), InlineData("Paint", "pxxnt", false), InlineData("Bloc", "blo", false)]
    public void Perdona_erratas(string name, string query, bool found) => Assert.Equal(found, Nova.Core.Quick.Fuzzy.Typo(Nova.Core.Quick.Fuzzy.Fold(name), query) > 0);

    [Fact]
    public void Encuentra_palabras_en_otro_orden_por_debajo_de_lo_exacto() { Assert.Equal(290, Nova.Core.Quick.Fuzzy.Score("informe anual 2025.pdf", "2025 informe")); Assert.Equal(0, Nova.Core.Quick.Fuzzy.Score("informe anual", "informe zz")); }

    [Fact]
    public void Fuzzy_ranks_as_expected()
    {
        Assert.Equal("camion espana", Fuzzy.Fold("CAMIÓN España")); Assert.Equal("foto_1.png", Fuzzy.Fold("Foto_1.PNG"));
        int S(string n, string q) => Fuzzy.Score(Fuzzy.Fold(n), q);
        Assert.True(S("Steam", "ste") > S("Visual Studio", "stu"));
        Assert.True(S("Visual Studio Code", "vsc") > S("Curvas canvas", "vsc"));
        Assert.True(S("Configuración", "configuracion") == 1000);
        Assert.Equal(0, S("Steam", "xyz"));
        Assert.Equal(0, S("billboards_cache", "bloc"));
        Assert.True(S("Photoshop", "phtshp") > 0);
    }

    [Fact]
    public void Rename_swaps_numbers_and_blocks_collisions()
    {
        using var t = new TempDir();
        string a = t.Write("a.txt", "A"), b = t.Write("b.txt", "B");
        BatchRename.Apply([new(a, b, null), new(b, a, null)]);
        Assert.Equal("B", File.ReadAllText(a));

        var plan = BatchRename.Plan([a, b], new(Pattern: "foto-{n:000}", Start: 9));
        Assert.Equal(["foto-009.txt", "foto-010.txt"], plan.Select(p => p.ToName));
        Assert.All(BatchRename.Plan([a, b], new(Pattern: "igual")), p => Assert.NotNull(p.Error));
        t.Write("c.txt");
        Assert.Equal("Ya existe", BatchRename.Plan([a], new(Find: "a", Replace: "c"))[0].Error);
        Assert.Equal("$1.txt", BatchRename.Plan([a], new(Find: "a", Replace: "$1"))[0].ToName);
        Assert.NotNull(BatchRename.Plan([a], new(Prefix: @"..\"))[0].Error);
    }

    [Fact]
    public async Task Duplicates_need_equal_content()
    {
        using var t = new TempDir();
        var head = new string('a', 70000);
        t.Write("1.bin", head + "X"); t.Write(@"s\2.bin", head + "X"); t.Write("3.bin", head + "Y");
        var g = Assert.Single(await Duplicates.FindAsync(t.Path, 1, null, default));
        Assert.Equal([t["1.bin"], t[@"s\2.bin"]], g.Paths);
    }

    [Fact]
    public async Task Sizes_empty_folders_and_compare()
    {
        using var t = new TempDir();
        t.Write(@"l\a.txt", "12345"); t.Write(@"l\s\b.txt", "123"); t.Write(@"r\a.txt", "12345"); t.Write(@"r\c.txt", "1"); Directory.CreateDirectory(t[@"l\v\v2"]);
        File.SetLastWriteTime(t[@"r\a.txt"], DateTime.Now.AddDays(-3));
        var n = await SpaceAnalyzer.AnalyzeAsync(t["l"], null, default);
        Assert.Equal((8, 2), (n.Size, n.Files)); Assert.Equal(8, SpaceAnalyzer.Total(t["l"], default));
        Assert.Throws<OperationCanceledException>(() => SpaceAnalyzer.Total(t["l"], new(true))); // al cambiar de carpeta se deja a medias
        Assert.Equal([t[@"l\v\v2"], t[@"l\v"]], await SpaceAnalyzer.EmptyFoldersAsync(t["l"], default));
        async Task<CompareState> A(bool hash) => (await FolderCompare.RunAsync(t["l"], t["r"], hash, default)).Single(i => i.Relative == "a.txt").State;
        Assert.Equal(CompareState.Different, await A(false));
        Assert.Equal(CompareState.Same, await A(true));
    }

    [Fact]
    public void Each_folder_keeps_its_own_look()
    {
        var f = new Nova.Core.FilesSettings(); for (int i = 0; i < 310; i++) f.Remember(new() { Path = $@"C:\{i}" });
        f.Remember(new() { Path = @"c:\309", Sort = Nova.Core.SortKey.Size, Descending = true });
        Assert.Equal(300, f.Looks.Count); Assert.Null(f.LookOf(@"C:\5")); Assert.Equal(Nova.Core.SortKey.Size, f.LookOf(@"C:\309")!.Sort);
        f.RememberLooks = false; Assert.Null(f.LookOf(@"C:\309"));
    }

    [Fact]
    public void Organizer_moves_and_undoes()
    {
        using var t = new TempDir();
        t.Write(@"d\foto.png", "f"); t.Write(@"d\acceso.lnk"); t.Write(@"d\doc.pdf"); t.Write(@"d\bajando.crdownload"); t.Write(@"d\Imágenes\foto.png", "previa");
        var plan = Organizer.Plan(t["d"], [new OrganizeRule { Extensions = "pdf", Destination = t["PDF"] }]);
        Assert.Equal(2, plan.Count);
        var (moved, errors) = Organizer.Apply(plan);
        Assert.Empty(errors);
        Assert.True(File.Exists(t[@"PDF\doc.pdf"]));
        Assert.Equal("previa", File.ReadAllText(t[@"d\Imágenes\foto.png"]));
        Assert.Equal((2, 0), (Organizer.UndoLast() is var (n, e) ? n : 0, e.Count));
        Assert.Equal("f", File.ReadAllText(t[@"d\foto.png"]));
        Assert.False(Directory.Exists(t["PDF"]));
    }

    [Fact]
    public void Settings_survive_a_corrupt_file()
    {
        using var t = new TempDir();
        var s = new Settings { Notes = "uno" };
        SettingsStore.Save(s, t["s.json"]); s.Notes = "dos"; SettingsStore.Save(s, t["s.json"]);
        Assert.Equal("dos", SettingsStore.Load(t["s.json"]).Notes);
        File.WriteAllText(t["s.json"], "{ roto");
        Assert.Equal("uno", SettingsStore.Load(t["s.json"]).Notes);
        Assert.True(File.Exists(t["s.json.corrupt"]));
    }

    [Fact]
    public void Listar_no_entra_en_las_carpetas_que_se_saltan()
    {
        using var t = new TempDir(); t.Write(@"web\Node_Modules\x\dentro.js"); t.Write(@"web\objeto\si.txt");
        Assert.Equal(["Node_Modules", "objeto", "si.txt", "web"], DirectoryLister.List(t.Path, recursive: true, skip: ["node_modules", "obj"]).Select(e => e.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Natural_order() => Assert.Equal(["f2", "f10"], new[] { "f10", "f2" }.Order(NaturalComparer.Instance));

    [Fact]
    public async Task Performance_measurements()
    {
        using var t = new TempDir();
        for (int i = 0; i < 20000; i++) File.Create(t[$"archivo {i:00000}.txt"]).Dispose();
        DirectoryLister.List(t.Path).Count(); // calentar
        var sw = Stopwatch.StartNew();
        var list = DirectoryLister.List(t.Path).ToList();
        var listing = sw.Elapsed; sw.Restart();
        list.Sort((a, b) => NaturalComparer.Instance.Compare(a.Name, b.Name));
        var sorting = sw.Elapsed; sw.Restart();
        int n = 0;
        await FileSearch.RunAsync([t.Path], SearchQuery.Parse("19"), false, _ => Interlocked.Increment(ref n), default);
        TestContext.Current.TestOutputHelper!.WriteLine($"20.000 archivos · listar {listing.TotalMilliseconds:0.0} ms · ordenar {sorting.TotalMilliseconds:0.0} ms · buscar {sw.Elapsed.TotalMilliseconds:0.0} ms");
        Assert.Equal(20000, list.Count);
        Assert.True(listing.TotalSeconds < 2, "Listar 20.000 archivos no debería pasar de 2 s ni en un equipo lento");
    }
}
