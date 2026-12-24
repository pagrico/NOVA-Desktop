using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Nova.App.Shell;
using Nova.Core;
using Nova.Core.Files;
using Nova.Core.Media;

namespace Nova.App.Media;

/// <summary>La biblioteca: lo que hay en las carpetas que el usuario ha elegido. Solo se lee; nunca se mueve ni se cambia un archivo.</summary>
static class Library
{
    sealed class Index { public List<MediaItem> Items { get; set; } = []; }
    static string IndexPath => Path.Combine(AppPaths.Data, "multimedia-indice.json"); static string StatePath => Path.Combine(AppPaths.Data, "multimedia.json");
    static MediaSettings S => App.Settings.Media; static Task? loading; static CancellationTokenSource? scan; static bool dirty; static long scanned, told;

    /// <summary>Se cambia entera: quien la esté recorriendo sigue con la suya.</summary>
    public static IReadOnlyList<MediaItem> Items { get; private set; } = [];
    public static MediaState State { get; private set; } = new();
    /// <summary>Se avisa siempre en el hilo de la interfaz.</summary>
    public static event Action? Changed;
    /// <summary>Solo el texto de <see cref="Progress"/>.</summary>
    public static event Action? Progressed;
    public static bool Scanning => scan is not null; public static string Progress { get; private set; } = "";

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    public static Task LoadAsync() => loading ??= LoadCoreAsync();
    static async Task LoadCoreAsync()
    {
        var (items, state) = await Task.Run(() => (SettingsStore.Read<Index>(IndexPath).Items, SettingsStore.Read<MediaState>(StatePath))); State = state; Items = items; Changed?.Invoke();
    }

    /// <summary>Para el buscador: carga lo que ya se sabe, sin mirar los discos.</summary>
    public static void Warm() { if (S.Folders.Count > 0) _ = LoadAsync(); }

    /// <summary>Mira las carpetas si hace rato que no se mira, o si se pide.</summary>
    public static async Task RefreshAsync(bool force = false, bool reread = false)
    {
        await LoadAsync(); if (Scanning && !force || !force && scanned != 0 && Environment.TickCount64 - scanned < 300_000) return;
        scan?.Cancel(); var mine = scan = new(); var ct = mine.Token; Progress = "Buscando…"; Changed?.Invoke(); var folders = S.Folders.Select(f => new MediaFolder { Path = f.Path, Kind = f.Kind }).ToList(); var known = Items;
        try { await Task.Run(() => Scan(folders, known, reread, ct), ct); scanned = Environment.TickCount64; }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Buscar en la biblioteca", ex); }
        finally { if (scan == mine) { scan = null; Progress = ""; Changed?.Invoke(); } }
    }

    static void Scan(List<MediaFolder> folders, IReadOnlyList<MediaItem> known, bool reread, CancellationToken ct)
    {
        var before = known.DistinctBy(i => i.Path).ToDictionary(i => i.Path); var now = DateTime.UtcNow; var all = new Dictionary<string, (MediaItem Item, FolderKind Kind)>(StringComparer.OrdinalIgnoreCase);
        // De más concreta a menos: una carpeta de series dentro de otra de vídeos manda en lo suyo.
        foreach (var f in folders.OrderByDescending(f => f.Path.Length))
        {
            // Un disco desconectado no vacía la biblioteca: lo suyo sigue ahí para cuando vuelva.
            if (!Directory.Exists(f.Path)) { foreach (var i in known.Where(i => Inside(i.Path, f.Path))) all.TryAdd(i.Path, (i, f.Kind)); continue; }
            foreach (var group in DirectoryLister.List(f.Path, recursive: true).Where(e => { ct.ThrowIfCancellationRequested(); return !e.IsDirectory && FileKinds.Of(e.Name) is FileKind.Audio or FileKind.Video or FileKind.Image; }).GroupBy(e => Path.GetDirectoryName(e.Path)))
                foreach (var i in MediaRules.Classify([.. group], f.Kind, now)) all.TryAdd(i.Path, (before.TryGetValue(i.Path, out var old) && old.Size == i.Size && old.Modified == i.Modified && old.Read && !reread ? old : Since(i, old), f.Kind));
        }
        var items = all.Values.Select(v => v.Item).ToList(); Publish(items);
        var fresh = all.Values.Where(v => !v.Item.Read).ToList(); int done = 0; long last = Environment.TickCount64;
        Parallel.ForEach(fresh, new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4), CancellationToken = ct }, v =>
        {
            Tags.Read(v.Item); MediaRules.Refine(v.Item, v.Kind); int n = Interlocked.Increment(ref done); long t = Environment.TickCount64, l = Interlocked.Read(ref last);
            if (n % 50 == 0) { Progress = $"Leyendo datos: {n:N0} de {fresh.Count:N0}"; if (t - told > 400) { told = t; Ui(() => Progressed?.Invoke()); } } if (t - l > 8000 && Interlocked.CompareExchange(ref last, t, l) == l) Publish(items);
        });
        if (fresh.Count > 0 || items.Count != known.Count) { Publish(items); SettingsStore.Write(IndexPath, new Index { Items = items }); }
    }
    /// <summary>Un archivo que cambia no es nuevo.</summary>
    static MediaItem Since(MediaItem i, MediaItem? old) { if (old is not null) i.Added = old.Added; return i; }
    static void Publish(List<MediaItem> items) => Ui(() => { Items = items; Changed?.Invoke(); });
    static bool Inside(string path, string folder) => path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    public static void AddFolder(string path, FolderKind kind) { if (S.Folders.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))) return; S.Folders.Add(new() { Path = path, Kind = kind }); App.SaveSettings(); _ = RefreshAsync(true); }
    public static void RemoveFolder(MediaFolder f) { S.Folders.Remove(f); App.SaveSettings(); _ = RefreshAsync(true); }

    /// <summary>Un archivo de fuera de la biblioteca, para poder reproducirlo igual.</summary>
    public static MediaItem? Of(string path)
    {
        if (Items.FirstOrDefault(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)) is { } i) return i; var f = new FileInfo(path); if (!f.Exists) return null;
        var kind = FileKinds.Of(path) switch { FileKind.Audio => FolderKind.Music, FileKind.Image => FolderKind.Photos, _ => FolderKind.Auto }; var made = MediaRules.Classify([new(path, f.Name, false, f.Length, f.LastWriteTime, FileAttributes.Normal)], kind, DateTime.UtcNow).FirstOrDefault(); if (made is not null) Tags.Read(made); return made;
    }

    // ---------- Lo del usuario ----------

    public static bool IsFavorite(MediaItem i) => State.Favorites.Contains(i.Path);
    public static void ToggleFavorite(MediaItem i) { if (!State.Favorites.Remove(i.Path)) State.Favorites.Insert(0, i.Path); Touch(); }
    public static void Seen(MediaItem i, double position, double total, bool start = false) { if (!S.Remember || i.Kind == MediaKind.Photo) return; State.Seen(i.Path, position, total, DateTime.Now, start); dirty = true; }
    public static void Touch() { dirty = true; Save(); Changed?.Invoke(); }
    public static void Save() { if (!dirty) return; dirty = false; try { SettingsStore.Write(StatePath, State); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { dirty = true; Log.Error("Guardar favoritos y listas", ex); } }
    public static List<MediaItem> Find(IEnumerable<string> paths) { var by = Items.DistinctBy(i => i.Path).ToDictionary(i => i.Path, StringComparer.OrdinalIgnoreCase); return [.. paths.Select(p => by.TryGetValue(p, out var i) ? i : File.Exists(p) ? Of(p) : null).OfType<MediaItem>()]; }
}

/// <summary>Los datos de dentro de cada archivo, con los lectores que trae Windows.</summary>
static class Tags
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetPropertyStoreFromParsingName(string path, nint bind, int flags, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("propsys.dll")] static extern int PropVariantToStringAlloc(in PROPVARIANT v, out nint text);
    [DllImport("propsys.dll")] static extern ulong PropVariantToUInt64WithDefault(in PROPVARIANT v, ulong other);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);
    static readonly Guid Music = new("56A3372E-CE9C-11D2-9F0E-006097C686F6"), Summary = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), Audio = new("64440490-4C8B-11D1-8B70-080036B11A03"), Film = new("64440491-4C8B-11D1-8B70-080036B11A03"), Photo = new("14B81DA1-0135-4D31-96D9-6CBFC9671A99");

    public static void Read(MediaItem i)
    {
        i.Read = true;
        try
        {
            if (i.Kind == MediaKind.Photo) switch (Path.GetExtension(i.Path).ToLowerInvariant()) { case ".jpg" or ".jpeg": i.Taken = ExifDate.Read(i.Path); return; case ".heic" or ".heif" or ".tif" or ".tiff" or ".raw" or ".cr2" or ".nef" or ".avif": break; default: return; } // los demás no guardan la fecha
            if (SHGetPropertyStoreFromParsingName(i.Path, 0, 0, typeof(IPropertyStore).GUID, out var s) != 0) return; // Windows no sabe leerlo: queda lo que diga el nombre
            try
            {
                if (i.Kind == MediaKind.Photo) { i.Taken = Date(s, Photo, 36867); return; }
                i.Seconds = Number(s, Audio, 3) / 1e7;
                if (i.Kind != MediaKind.Song) { i.Width = (int)Number(s, Film, 3); i.Height = (int)Number(s, Film, 4); return; } // el título de un vídeo suele ser publicidad de quien lo grabó
                if (Text(s, Summary, 2) is { Length: > 0 } title) i.Title = title; if (Text(s, Music, 2) is { Length: > 0 } artist) i.Artist = artist; i.AlbumArtist = Text(s, Music, 13); i.Album = Text(s, Music, 4); i.Genre = Text(s, Music, 11); i.Year = (int)Number(s, Music, 5); if (Number(s, Music, 7) is > 0 and < 1000 and var t) i.Track = (int)t;
                if (int.TryParse(Text(s, Music, 37).Split('/')[0], out var disc)) i.Disc = disc;
            }
            finally { Marshal.ReleaseComObject(s); i.Reset(); }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or IOException or UnauthorizedAccessException) { }
    }
    static string Text(IPropertyStore s, Guid f, int id) { s.GetValue(new() { fmt = f, pid = id }, out var v); try { if (v.vt == 0 || PropVariantToStringAlloc(v, out var p) != 0) return ""; var t = Marshal.PtrToStringUni(p) ?? ""; Marshal.FreeCoTaskMem(p); return t.Trim(); } finally { PropVariantClear(ref v); } }
    static ulong Number(IPropertyStore s, Guid f, int id) { s.GetValue(new() { fmt = f, pid = id }, out var v); try { return v.vt == 0 ? 0 : PropVariantToUInt64WithDefault(v, 0); } finally { PropVariantClear(ref v); } }
    static DateTime? Date(IPropertyStore s, Guid f, int id) { s.GetValue(new() { fmt = f, pid = id }, out var v); try { return v.vt == 64 && (long)v.p > 0 ? DateTime.FromFileTimeUtc((long)v.p).ToLocalTime() : null; } finally { PropVariantClear(ref v); } }
}

/// <summary>Carátulas y miniaturas: la imagen que haya al lado, la de dentro del archivo o un fotograma.</summary>
static class Covers
{
    static readonly ConcurrentDictionary<(string, int), WeakReference<ImageSource>> cache = new(); static readonly ConcurrentDictionary<string, string?> beside = new(); static readonly string[] names = ["cover", "folder", "front", "portada", "caratula"], posters = ["poster", "folder", "cover", "portada", "caratula"], kinds = [".jpg", ".jpeg", ".png", ".webp"];

    public static async Task<ImageSource?> GetAsync(MediaItem i, int pixels)
    {
        if (cache.TryGetValue((i.Path, pixels), out var w) && w.TryGetTarget(out var known)) return known;
        var image = await Task.Run(() => Beside(i)) is { } file ? await Icons.ThumbnailAsync(file, pixels) : null; image ??= await Icons.ThumbnailAsync(i.Path, pixels); if (image is null) return null;
        if (cache.Count > 3000) foreach (var (k, v) in cache) if (!v.TryGetTarget(out _)) cache.TryRemove(k, out _); cache[(i.Path, pixels)] = new(image); return image;
    }
    static string? Beside(MediaItem i)
    {
        if (i.Kind is MediaKind.Photo or MediaKind.Video) return null; var stem = Path.Combine(i.Folder, Path.GetFileNameWithoutExtension(i.Path)); if (i.Kind != MediaKind.Song && kinds.Select(k => stem + k).FirstOrDefault(File.Exists) is { } own) return own;
        return beside.GetOrAdd(i.Folder + (i.Kind == MediaKind.Song ? "|s" : "|v"), _ => (i.Kind == MediaKind.Song ? names : posters).SelectMany(n => kinds.Select(k => Path.Combine(i.Folder, n + k))).FirstOrDefault(File.Exists));
    }
    public static void Into(System.Windows.Controls.Border b, MediaItem i, int pixels, string glyph)
    {
        b.Child = Ui.Make.Glyph(glyph, 26, "Dim"); Ui.Make.Res(b, System.Windows.Controls.Border.BackgroundProperty, "Raised"); _ = LoadAsync();
        async Task LoadAsync() { if (await GetAsync(i, pixels) is { } image) { b.Child = null; b.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill }; } }
    }
}
