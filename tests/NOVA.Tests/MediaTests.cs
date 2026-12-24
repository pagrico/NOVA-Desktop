using Nova.Core.Files;
using Nova.Core.Media;

namespace Nova.Tests;

public class MediaTests
{
    [Theory, InlineData("The.Matrix.1999.1080p.BluRay.x264", "The Matrix", 1999), InlineData("Scary Movie (2026) [Bluray 1080p][Esp]", "Scary Movie", 2026), InlineData("2012 (2009)", "2012", 2009), InlineData("1917", "1917", 0), InlineData("Blade Runner 2049 (2017)", "Blade Runner 2049", 2017), InlineData("Dune_Parte_Dos_2160p", "Dune Parte Dos", 0), InlineData("Vacaciones en la playa", "Vacaciones en la playa", 0)]
    public void Limpia_nombres_de_pelicula(string name, string title, int year) { var c = MediaRules.Clean(name); Assert.Equal((title, year), (c.Title, c.Year)); }

    [Theory]
    [InlineData(@"D:\S\Breaking.Bad.S02E05.720p.mkv", "Breaking Bad", 2, 5, "Episodio 5")]
    [InlineData(@"D:\S\La casa 1x03 - El plan.mp4", "La casa", 1, 3, "El plan")]
    [InlineData(@"D:\S\Dark (2017)\Temporada 3\04 Origen.mkv", "Dark", 3, 4, "Origen")]
    [InlineData(@"D:\S\Los Simpson [HDTV][Cap.1012].avi", "Los Simpson", 10, 12, "Episodio 12")]
    [InlineData(@"D:\S\Friends\Friends T01E02 El de la ecografía.avi", "Friends", 1, 2, "El de la ecografía")]
    public void Reconoce_episodios(string path, string show, int season, int episode, string title) { var i = MediaRules.Video(path, FolderKind.Auto); Assert.Equal((MediaKind.Episode, show, season, episode, title), (i.Kind, i.Show, i.Season, i.Episode, i.Title)); }

    [Theory, InlineData(@"D:\V\VID_20240512_1080p.mp4", MediaKind.Video), InlineData(@"D:\V\2023-08-01 playa.mp4", MediaKind.Video), InlineData(@"D:\V\cumple 2023.mp4", MediaKind.Movie), InlineData(@"D:\V\Juego 1920x1080.mp4", MediaKind.Video), InlineData(@"D:\Compartido\The Family Plan 2 (2025) [Bluray 1080p][Esp]\pelicula.mkv", MediaKind.Movie)]
    public void Distingue_peliculas_de_videos_propios(string path, MediaKind kind) => Assert.Equal(kind, MediaRules.Video(path, FolderKind.Auto).Kind);
    [Fact]
    public void Si_el_archivo_no_dice_nada_manda_la_carpeta() { var i = MediaRules.Video(@"D:\C\The Family Plan 2 (2025) [Bluray 1080p][Esp]\pelicula.mkv", FolderKind.Auto); Assert.Equal(("The Family Plan 2", 2025), (i.Title, i.Year)); }

    [Fact]
    public void Las_caratulas_y_el_codigo_no_entran_en_la_biblioteca()
    {
        static FileEntry F(string name, long size = 5_000_000) => new($@"D:\M\{name}", name, false, size, DateTime.Now, FileAttributes.Normal); string[] Names(FolderKind k, params FileEntry[] f) => [.. MediaRules.Classify(f, k, DateTime.UtcNow).Select(i => $"{i.Kind}:{i.Title}")];
        Assert.Equal(["Song:Uno", "Song:Dos"], Names(FolderKind.Auto, F("01 - Uno.mp3"), F("02. Grupo - Dos.flac"), F("cover.jpg"), F("otra.png")));
        Assert.Equal(["Photo:playa"], Names(FolderKind.Auto, F("playa.jpg"), F("poster.jpg"), F("app.ts", 2000), F("logo.svg"))); Assert.Equal(["Movie:Peli"], Names(FolderKind.Auto, F("Peli (2020).mkv"), F("Peli (2020).jpg"), F("sample.mkv")));
        Assert.Equal([], Names(FolderKind.Music, F("a.jpg"), F("b.mp4"))); var s = MediaRules.Classify([F("07 Queen - Radio Ga Ga.mp3")], FolderKind.Music, DateTime.UtcNow)[0]; Assert.Equal((7, "Queen", "Radio Ga Ga"), (s.Track, s.Artist, s.Title));
    }

    [Fact]
    public void Busca_sin_acentos_y_filtra_por_duracion_y_fecha()
    {
        MediaItem[] all = [new() { Path = "a.mp3", Title = "Canción triste", Artist = "Ñu", Seconds = 200, Modified = new(2020, 1, 1) }, new() { Path = "b.mkv", Kind = MediaKind.Movie, Title = "Alien", Year = 1979, Seconds = 7000, Modified = new(2024, 1, 1) }, new() { Path = "c.jpg", Kind = MediaKind.Photo, Title = "playa", Modified = new(2010, 1, 1), Taken = new(2025, 7, 1) }];
        string Of(MediaQuery q) => string.Join(",", q.Apply(all).Select(i => i.Path)); Assert.Equal("a.mp3", Of(new("cancion nu"))); Assert.Equal("b.mkv", Of(new("1979"))); Assert.Equal("", Of(new("alien triste")));
        Assert.Equal("b.mkv", Of(new(Min: 3600))); Assert.Equal("a.mp3", Of(new(Max: 600))); Assert.Equal("c.jpg", Of(new(Since: new(2025, 1, 1)))); Assert.Equal("c.jpg,b.mkv,a.mp3", Of(new(Order: MediaOrder.Newest))); Assert.False(new MediaQuery(Order: MediaOrder.Newest).Active);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Lee_la_fecha_de_la_foto_de_su_cabecera(bool little)
    {
        var t = new List<byte>(); void N(int v, int bytes) { for (int i = 0; i < bytes; i++) t.Add((byte)(v >> 8 * (little ? i : bytes - 1 - i))); } void Tag(int id, int type, int count, int value) { N(id, 2); N(type, 2); N(count, 4); N(value, 4); }
        t.AddRange(little ? "II"u8 : "MM"u8); N(42, 2); N(8, 4); N(1, 2); Tag(0x8769, 4, 1, 26); N(0, 4); N(1, 2); Tag(0x9003, 2, 20, 44); N(0, 4); t.AddRange("2019:07:14 21:05:09\0"u8);
        byte[] exif = [.. "Exif\0\0"u8, .. t], jpg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xE1, (byte)((exif.Length + 2) >> 8), (byte)(exif.Length + 2), .. exif, 0xFF, 0xDA, 0, 2];
        Assert.Equal(new DateTime(2019, 7, 14, 21, 5, 9), ExifDate.Read(new MemoryStream(jpg))); for (int cut = 0; cut < jpg.Length; cut++) ExifDate.Read(new MemoryStream(jpg[..cut])); // recortada no debe fallar
        for (int i = 0; i < jpg.Length; i++) { var bad = (byte[])jpg.Clone(); bad[i] = 0xFF; ExifDate.Read(new MemoryStream(bad)); } Assert.Null(ExifDate.Read(new MemoryStream("no es una foto"u8.ToArray())));
    }

    [Fact]
    public void Recuerda_por_donde_ibas_salvo_al_principio_y_al_final()
    {
        var s = new MediaState(); var now = DateTime.Now; s.Seen("a", 0, 0, now, start: true); Assert.Equal(1, s.Played["a"].Count);
        s.Seen("a", 10, 1000, now); Assert.Equal(0, s.Played["a"].Position); s.Seen("a", 500, 1000, now); Assert.Equal(500, s.Played["a"].Position); s.Seen("a", 960, 1000, now); Assert.Equal(0, s.Played["a"].Position);
        for (int i = 0; i < 600; i++) s.Seen($"n{i}", 100, 1000, now.AddMinutes(i + 1)); Assert.Equal(500, s.Played.Count); Assert.False(s.Played.ContainsKey("a"));
    }
    [Fact]
    public void Los_datos_propios_se_guardan_y_se_recuperan_de_la_copia()
    {
        var dir = Directory.CreateTempSubdirectory("nova-"); var path = Path.Combine(dir.FullName, "m.json");
        try { var s = new MediaState { Lists = [new() { Name = "Viaje", Paths = ["x"] }] }; Nova.Core.SettingsStore.Write(path, s); s.Favorites.Add("y"); Nova.Core.SettingsStore.Write(path, s); File.WriteAllText(path, "{roto"); Assert.Equal("Viaje", Nova.Core.SettingsStore.Read<MediaState>(path).Lists[0].Name); }
        finally { dir.Delete(true); }
    }
}
