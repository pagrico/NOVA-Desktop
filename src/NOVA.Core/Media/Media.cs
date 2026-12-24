using System.Text.RegularExpressions;
using Nova.Core.Files;

namespace Nova.Core.Media;

public enum MediaKind { Song, Movie, Episode, Video, Photo }
public enum FolderKind { Auto, Music, Movies, Series, Videos, Photos }

/// <summary>Una carpeta que el usuario ha dado a la biblioteca. NOVA solo la lee.</summary>
public sealed class MediaFolder { public string Path { get; set; } = ""; public FolderKind Kind { get; set; } }

public sealed class MediaSettings
{
    public List<MediaFolder> Folders { get; set; } = [];
    public double Volume { get; set; } = 0.6;
    public bool Shuffle { get; set; }
    /// <summary>0: no repetir. 1: toda la lista. 2: la misma.</summary>
    public int Repeat { get; set; }
    /// <summary>Seguir un vídeo por donde se dejó.</summary>
    public bool Resume { get; set; } = true;
    public bool Subtitles { get; set; } = true;
    public double SubtitleSize { get; set; } = 26;
    /// <summary>Apuntar lo que se reproduce, para «Seguir viendo» y «Recientes».</summary>
    public bool Remember { get; set; } = true;
    public int SlideSeconds { get; set; } = 5;
}

public sealed class MediaItem
{
    public string Path { get; set; } = "";
    public MediaKind Kind { get; set; }
    public long Size { get; set; }
    public DateTime Modified { get; set; }
    public DateTime Added { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public string Album { get; set; } = "";
    public string Genre { get; set; } = "";
    public int Track { get; set; }
    public int Disc { get; set; }
    public int Year { get; set; }
    public double Seconds { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string Show { get; set; } = "";
    public int Season { get; set; }
    public int Episode { get; set; }
    public DateTime? Taken { get; set; }
    /// <summary>Ya se han leído los datos de dentro del archivo.</summary>
    public bool Read { get; set; }

    /// <summary>Todo por lo que se puede encontrar, ya sin acentos ni mayúsculas. Cambia al leer los datos del archivo.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Folded => folded ??= Quick.Fuzzy.Fold($"{Title} {Artist} {AlbumArtist} {Album} {Genre} {Show} {(Year > 0 ? Year : "")} {System.IO.Path.GetFileName(Path)}"); string? folded;
    public void Reset() => folded = null;
    [System.Text.Json.Serialization.JsonIgnore] public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    [System.Text.Json.Serialization.JsonIgnore] public DateTime Date => Taken ?? Modified.ToLocalTime();
    [System.Text.Json.Serialization.JsonIgnore] public string By => AlbumArtist.Length > 0 ? AlbumArtist : Artist;
    [System.Text.Json.Serialization.JsonIgnore] public string Subtitle => Kind switch { MediaKind.Song => string.Join(" · ", new[] { Artist, Album }.Where(s => s.Length > 0)), MediaKind.Episode => $"{Show} · T{Season} E{Episode}", MediaKind.Movie => Year > 0 ? $"{Year}" : "", MediaKind.Photo => Date.ToString("d MMM yyyy"), _ => System.IO.Path.GetFileName(Folder) };
}

public sealed class Played { public DateTime When { get; set; } public double Position { get; set; } public int Count { get; set; } }
public sealed class Playlist { public string Name { get; set; } = ""; public List<string> Paths { get; set; } = []; }

/// <summary>Lo que es del usuario y no de los archivos: favoritos, por dónde iba y sus listas.</summary>
public sealed class MediaState
{
    const int Remembered = 500;
    public List<string> Favorites { get; set; } = [];
    public Dictionary<string, Played> Played { get; set; } = [];
    public List<Playlist> Lists { get; set; } = [];

    /// <summary>Apunta que se ha visto hasta aquí. Si apenas ha empezado o casi ha terminado, la próxima vez va desde el principio.</summary>
    public void Seen(string path, double position, double total, DateTime now, bool start = false)
    {
        if (!Played.TryGetValue(path, out var p)) Played[path] = p = new(); p.When = now; if (start) { p.Count++; return; }
        p.Position = position < 30 || total > 0 && position > total * 0.95 ? 0 : position;
        if (Played.Count > Remembered) foreach (var old in Played.OrderBy(x => x.Value.When).Take(Played.Count - Remembered).Select(x => x.Key).ToList()) Played.Remove(old);
    }
}

public enum MediaOrder { Name, Newest, Oldest, Longest, Shortest, Largest }

/// <summary>Lo que se está buscando y con qué filtros.</summary>
public sealed record MediaQuery(string Text = "", double Min = 0, double Max = 0, DateTime? Since = null, MediaOrder? Order = null)
{
    public bool Active => Text.Trim().Length > 0 || Filtered; public bool Filtered => Min > 0 || Max > 0 || Since is not null;
    /// <param name="usual">El orden si no se ha elegido otro.</param>
    public List<MediaItem> Apply(IEnumerable<MediaItem> items, MediaOrder usual = MediaOrder.Name)
    {
        var words = Quick.Fuzzy.Fold(Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = items.Where(i => words.All(i.Folded.Contains) && (Min <= 0 && Max <= 0 || i.Kind != MediaKind.Photo && i.Seconds > 0 && i.Seconds >= Min && (Max <= 0 || i.Seconds < Max)) && (Since is null || i.Date >= Since));
        return [.. (Order ?? usual) switch { MediaOrder.Newest => found.OrderByDescending(i => i.Date), MediaOrder.Oldest => found.OrderBy(i => i.Date), MediaOrder.Longest => found.OrderByDescending(i => i.Seconds), MediaOrder.Shortest => found.OrderBy(i => i.Seconds), MediaOrder.Largest => found.OrderByDescending(i => i.Size), _ => found.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase) }];
    }
}

/// <summary>Qué es cada archivo, por su nombre y por lo que tiene alrededor.</summary>
public static partial class MediaRules
{
    /// <param name="files">Los archivos de una sola carpeta.</param>
    public static List<MediaItem> Classify(IReadOnlyList<FileEntry> files, FolderKind kind, DateTime now)
    {
        var made = new List<MediaItem>(); bool music = kind == FolderKind.Music || files.Any(f => FileKinds.Of(f.Name) == FileKind.Audio); var videos = files.Where(f => FileKinds.Of(f.Name) == FileKind.Video).Select(f => Path.GetFileNameWithoutExtension(f.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            if (f.IsDirectory || f.IsHidden) continue; var stem = Path.GetFileNameWithoutExtension(f.Name); var ext = f.Extension; MediaItem i;
            switch (FileKinds.Of(f.Name))
            {
                case FileKind.Audio when kind is FolderKind.Auto or FolderKind.Music && ext != ".mid": i = Song(stem); break;
                case FileKind.Video when kind is not (FolderKind.Music or FolderKind.Photos) && (ext != ".ts" || f.Size > 4 << 20) && !Sample().IsMatch(stem): i = Video(f.Path, kind); break; // .ts también es TypeScript
                // Las carátulas no son fotos.
                case FileKind.Image when kind is FolderKind.Auto or FolderKind.Photos && ext is not (".svg" or ".ico" or ".psd") && (kind == FolderKind.Photos || !music && !videos.Contains(stem) && !Cover().IsMatch(stem)): i = new() { Kind = MediaKind.Photo, Title = stem }; break;
                default: continue;
            }
            i.Path = f.Path; i.Size = f.Size; i.Modified = f.Modified.ToUniversalTime(); i.Added = now; made.Add(i);
        }
        return made;
    }

    /// <summary>Con la duración ya leída: un vídeo suelto de más de una hora es una película.</summary>
    public static void Refine(MediaItem i, FolderKind kind) { if (kind == FolderKind.Auto && i.Kind == MediaKind.Video && i.Seconds >= 3600) i.Kind = MediaKind.Movie; }

    static MediaItem Song(string stem)
    {
        var m = SongName().Match(stem); var i = new MediaItem { Kind = MediaKind.Song }; if (m.Groups["n"].Success) i.Track = int.Parse(m.Groups["n"].Value);
        var rest = m.Groups["r"].Value.Replace('_', ' ').Trim(); int dash = rest.IndexOf(" - ", StringComparison.Ordinal); (i.Artist, i.Title) = dash > 0 ? (rest[..dash].Trim(), rest[(dash + 3)..].Trim()) : ("", rest); if (i.Title.Length == 0) i.Title = stem; return i;
    }

    public static MediaItem Video(string path, FolderKind kind)
    {
        var stem = Path.GetFileNameWithoutExtension(path); string parent = Path.GetFileName(Path.GetDirectoryName(path)) ?? "", above = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))) ?? ""; var season = Season().Match(parent);
        if (kind is FolderKind.Auto or FolderKind.Series)
        {
            var m = Episode().Match(stem); if (!m.Success) m = Cap().Match(stem);
            if (m.Success || (season.Success || kind == FolderKind.Series) && (m = Loose().Match(stem)).Success)
            {
                var show = Clean(m.Groups["show"].Value).Title; if (show.Length == 0) show = Clean(season.Success ? above : parent).Title;
                return new() { Kind = MediaKind.Episode, Show = show, Season = m.Groups["s"].Success ? int.Parse(m.Groups["s"].Value) : season.Success ? int.Parse(season.Groups[1].Value) : 1, Episode = int.Parse(m.Groups["e"].Value), Title = Clean(m.Groups["t"].Value).Title is { Length: > 0 } t ? t : $"Episodio {int.Parse(m.Groups["e"].Value)}" };
            }
        }
        var (title, year, tagged) = Clean(stem); var folder = Clean(parent);
        bool movie = kind == FolderKind.Movies || kind == FolderKind.Auto && !Camera().IsMatch(stem) && (year > 0 || tagged || folder.Year > 0 && folder.Tagged);
        if (!movie) return new() { Kind = MediaKind.Video, Title = stem };
        if (year == 0 && folder.Year > 0) (title, year) = (folder.Title, folder.Year); return new() { Kind = MediaKind.Movie, Title = title.Length > 0 ? title : stem, Year = year };
    }

    /// <summary>«The.Matrix.1999.1080p.BluRay.x264» → «The Matrix», 1999.</summary>
    public static (string Title, int Year, bool Tagged) Clean(string name)
    {
        if (!name.Contains(' ')) name = name.Replace('.', ' '); name = name.Replace('_', ' '); int year = 0; bool tagged = false;
        // El último año que no sea lo primero: «2012 (2009)» y «1917» son títulos.
        if (Year().Matches(name).LastOrDefault(m => name[..m.Index].Trim(' ', '(', '[', '-').Length > 0) is { } y) { year = int.Parse(y.Groups[1].Value); tagged = Tags().IsMatch(name[y.Index..]); name = name[..y.Index]; }
        if (Tags().Match(name) is { Success: true } t && (t.Index > 0 || !char.IsLetterOrDigit(name[0]))) { tagged = true; name = name[..t.Index]; }
        return (Gaps().Replace(Brackets().Replace(name, " "), " ").Trim(' ', '-', '.', '(', '[', ',', '–'), year, tagged);
    }

    [GeneratedRegex(@"^(?<show>.*?)[\s._-]*\b(?:s|t)(?<s>\d{1,2})[\s._-]*e(?<e>\d{1,3})\b(?<t>.*)$|^(?<show>.*?)[\s._\[(-]*\b(?<s>\d{1,2})x(?<e>\d{2,3})\b[\])]?(?<t>.*)$", RegexOptions.IgnoreCase)] private static partial Regex Episode();
    [GeneratedRegex(@"^(?<show>.*?)[\s._\[(-]*\bcap[\s._]*(?<s>\d{1,2})(?<e>\d{2})\b[\])]?(?<t>.*)$", RegexOptions.IgnoreCase)] private static partial Regex Cap();
    [GeneratedRegex(@"^(?<show>)(?:(?:episodio|episode|capitulo|capítulo|ep|cap)[\s._-]*)?(?<e>\d{1,3})\b(?<t>.*)$", RegexOptions.IgnoreCase)] private static partial Regex Loose();
    [GeneratedRegex(@"^(?:temporada|season|series|t|s)[\s._-]*(\d{1,2})\b", RegexOptions.IgnoreCase)] private static partial Regex Season();
    [GeneratedRegex(@"(?<!\d)((?:19|20)\d\d)(?![\dpx])")] private static partial Regex Year();
    [GeneratedRegex(@"[\s.\[(_-]*\b(?:2160p|1440p|1080[pi]|720p|576p|480p|4k|uhd|hdr10|blu-?ray|bdrip|brrip|web-?rip|web-?dl|hdtv|dvd-?rip|hdrip|microhd|x26[45]|h\.?26[45]|hevc|xvid|divx|remux|castellano|vose)\b", RegexOptions.IgnoreCase)] private static partial Regex Tags();
    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)")] private static partial Regex Brackets();
    [GeneratedRegex(@"\s+")] private static partial Regex Gaps();
    [GeneratedRegex(@"^(?:cover|folder|front|back|poster|fanart|banner|thumb|albumart.*|caratula|carátula|portada)\d*$", RegexOptions.IgnoreCase)] private static partial Regex Cover();
    [GeneratedRegex(@"^sample$|[\s._-]sample$", RegexOptions.IgnoreCase)] private static partial Regex Sample();
    [GeneratedRegex(@"^(?:vid|img|mov|pxl|gopr|gh|dji|wa|whatsapp|screen|captura|grabaci|\d{4}[-_.]?\d{2}[-_.]?\d{2})", RegexOptions.IgnoreCase)] private static partial Regex Camera();
    [GeneratedRegex(@"^(?:(?<n>\d{1,2})[\s._-]+(?=\D))?(?<r>.*)$")] private static partial Regex SongName();
}
