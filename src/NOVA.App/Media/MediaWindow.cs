using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nova.App.Files;
using Nova.App.Tools;
using Nova.App.Ui;
using Nova.Core.Files;
using Nova.Core.Media;

namespace Nova.App.Media;

/// <summary>El centro multimedia: la biblioteca, lo que suena y las fotos.</summary>
public sealed class MediaWindow : NovaWindow
{
    /// <summary>Un sitio al que se puede volver, tal como estaba.</summary>
    sealed record Place(string Page, object? Arg = null) { public double Scroll; }
    static readonly (string Page, string Name, string Glyph)[] Sections = [("home", "Inicio", "\uE80F"), ("music", "Música", "\uE8D6"), ("movies", "Películas", "\uE8B2"), ("series", "Series", "\uE7F4"), ("videos", "Vídeos", "\uE714"), ("photos", "Fotos", "\uEB9F"), ("favorites", "Favoritos", "\uEB51")];
    static readonly (MediaKind Kind, string Name)[] Kinds = [(MediaKind.Song, "Canciones"), (MediaKind.Movie, "Películas"), (MediaKind.Episode, "Episodios"), (MediaKind.Video, "Vídeos"), (MediaKind.Photo, "Fotos")];

    readonly StackPanel nav = new() { Margin = new(10, 4, 4, 0) }; readonly TextBox search = new() { Tag = "Buscar en tu biblioteca", Padding = new(12, 8, 12, 8), MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Stretch }; readonly ContentControl page = new() { Focusable = false }; readonly TextBlock heading = Make.Text("", 15, bold: true), status = Make.Text("", 11.5, dim: true, wrap: true);
    readonly Border bar; readonly DockPanel side, top; readonly Button back, filter; readonly DispatcherTimer typing; readonly Stack<Place> behind = new(); Place place = new("home"); MediaQuery query = new(); string musicTab = "albums", photoTab = "dates"; Action? refresh; IScrolls? wall; VideoView? video; VideoOverlay? overlay; MediaItem? playing;

    protected override string DockId => "nova:media";
    public MediaWindow() : base("NOVA Multimedia", 1180, 760)
    {
        Icon = App.IconImage; MinWidth = 820; MinHeight = 520; AutomationProperties.SetName(search, "Buscar en tu biblioteca");
        back = Make.Icon("\uE72B", "Volver (Alt+Izquierda)", Back); filter = Make.Button("Filtrar", () => FilterMenu().OpenBelow(filter!), "", "\uE71C");
        heading.VerticalAlignment = VerticalAlignment.Center; heading.TextTrimming = TextTrimming.CharacterEllipsis; DockPanel.SetDock(heading, Dock.Left); top = new() { Margin = new(20, 4, 20, 12), Children = { back, filter, heading, search } }; DockPanel.SetDock(back, Dock.Left); DockPanel.SetDock(filter, Dock.Right); search.Margin = new(6, 0, 10, 0);
        var foot = Make.Sides(status, Make.Row(0, Make.Icon("\uE72C", "Buscar archivos nuevos (F5)", () => _ = Library.RefreshAsync(true), 13), Make.Icon("\uE713", "Carpetas y opciones", () => App.ShowSettings("Multimedia"), 13))); foot.Margin = new(18, 6, 4, 10); status.VerticalAlignment = VerticalAlignment.Center;
        side = new() { Width = 206 }; DockPanel.SetDock(foot, Dock.Bottom); side.Children.Add(foot); side.Children.Add(Make.Scroll(nav));
        bar = new() { Child = new PlayerBar(this), Visibility = Visibility.Collapsed, BorderThickness = new(0, 1, 0, 0) }; bar.Res(Border.BorderBrushProperty, "Line").Res(Border.BackgroundProperty, "Panel");
        var main = new DockPanel { Children = { top, page } }; DockPanel.SetDock(top, Dock.Top); var middle = new DockPanel { Children = { side, main } }; DockPanel.SetDock(side, Dock.Left); Content = Make.Rows((Make.Star, middle), (Make.Auto, bar));

        typing = new(TimeSpan.FromMilliseconds(160), DispatcherPriority.Input, (_, _) => { typing!.Stop(); query = query with { Text = search.Text }; if (place.Page is "photo" or "video" or "queue") Go(new("home")); else Draw(); }, Dispatcher); typing.Stop();
        search.TextChanged += (_, _) => { typing.Stop(); typing.Start(); }; search.KeyDown += (_, e) => { if (e.Key == Key.Escape && search.Text.Length > 0) { search.Clear(); e.Handled = true; } };
        this.OnDropFiles(Dropped); Player.Changed += OnPlayer; Player.Ended += OnEnded; Library.Changed += OnLibrary; Library.Progressed += Status;
        Closed += (_, _) => { Leave(); Player.Changed -= OnPlayer; Player.Ended -= OnEnded; Library.Changed -= OnLibrary; Library.Progressed -= Status; if (Player.IsVideo || !Player.Playing) Player.Stop(); else Player.OnlySongs(); Library.Save(); App.SaveSettings(); };
        FullscreenChanged += () => { side.Visibility = IsFullscreen ? Visibility.Collapsed : Visibility.Visible; Chrome(); if (overlay is not null) overlay.Full = IsFullscreen; };
        Draw(); OnPlayer(); _ = Library.RefreshAsync();
    }

    // ---------- Navegación ----------

    void Go(Place to) { if (to.Page == place.Page && Equals(to.Arg, place.Arg)) return; if (place.Page != "video") { place.Scroll = wall?.Offset ?? 0; behind.Push(place); } place = to; Draw(); }
    void Home(string section) { behind.Clear(); if (query.Active) { search.Clear(); typing.Stop(); query = new(Order: query.Order); } place = new(section); Draw(); }
    void Back() { if (IsFullscreen) { SetFullscreen(false); if (place.Page == "video") return; } if (place.Page is "home" && behind.Count == 0) return; place = behind.Count > 0 ? behind.Pop() : new("home"); Draw(); }
    /// <summary>Suelta el vídeo: solo existe mientras se ve.</summary>
    void Leave() { overlay?.Close(); overlay = null; video?.Dispose(); video = null; if (page.Content is PhotoView p) p.Stop(); }

    void Draw()
    {
        if (video is not null && place.Page != "video") Player.Pause(); // sin imagen no sigue sonando
        Leave(); refresh = null; wall = null; DrawNav();
        page.Content = query.Active && place.Page is not ("video" or "photo" or "queue") ? Found() : place.Page switch
        {
            "music" => Music(), "movies" => Section("Películas", MediaKind.Movie), "series" => Series(), "videos" => Dated("Vídeos", MediaKind.Video), "photos" => Dated("Fotos", MediaKind.Photo), "favorites" => Favorites(),
            "album" => Album((string)place.Arg!), "artist" => Artist((string)place.Arg!), "show" => Episodes((string)place.Arg!), "folder" => InFolder(((string, MediaKind))place.Arg!), "list" => List((Playlist)place.Arg!), "queue" => Queue(), "video" => Video(), "photo" => new PhotoView(this, (IReadOnlyList<MediaItem>)place.Arg!, startPhoto), _ => Start(),
        };
        refresh?.Invoke(); Chrome();
    }
    void Chrome()
    {
        bool photo = place.Page == "photo", video = place.Page == "video"; top.Visibility = IsFullscreen ? Visibility.Collapsed : Visibility.Visible; search.Visibility = filter.Visibility = photo || video ? Visibility.Collapsed : Visibility.Visible; heading.Text = video && Player.Current is { } i ? string.Join("  ·  ", new[] { i.Title, i.Subtitle }.Where(x => x.Length > 0)) : ""; heading.Margin = new(video ? 8 : 0, 0, 0, 0); back.IsEnabled = behind.Count > 0 || place.Page != "home";
        bar.Visibility = Player.Current is null || IsFullscreen || photo && Player.IsVideo ? Visibility.Collapsed : Visibility.Visible; filter.Content = Make.Row(8, Make.Glyph("\uE71C", 14, query.Filtered || query.Order is not null ? "Accent" : "Text"), Make.Text("Filtrar"));
    }
    void DrawNav()
    {
        nav.Children.Clear(); void Add(string name, string glyph, bool on, Action run, ContextMenu? menu = null)
        {
            var g = Make.Glyph(glyph, 15, on ? "Accent" : "Dim"); g.Width = 30; var t = Make.Text(name, 13.5, bold: on); t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 140; var b = Make.Button(name, run, ""); b.Content = Make.Row(0, g, t); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(8, 9, 8, 9); if (on) b.Res(BackgroundProperty, "Raised"); b.ContextMenu = menu; nav.Children.Add(b);
        }
        foreach (var (p, name, glyph) in Sections) Add(name, glyph, !query.Active && (place.Page == p || place.Page is "album" or "artist" && p == "music" || place.Page == "show" && p == "series" || place.Page == "folder" && p == ((((string, MediaKind))place.Arg!).Item2 == MediaKind.Photo ? "photos" : "videos")), () => Home(p));
        var head = Make.Sides(Make.Text("Listas", 12, dim: true, bold: true), Make.Icon("\uE710", "Lista nueva", () => NewList([]), 11)); head.Margin = new(12, 14, 4, 2); ((FrameworkElement)head.Children[0]).VerticalAlignment = VerticalAlignment.Center; nav.Children.Add(head);
        foreach (var l in Library.State.Lists) Add(l.Name, "\uE90B", place.Page == "list" && place.Arg == l && !query.Active, () => { Home("home"); place = new("list", l); Draw(); }, ListMenu(l));
        Status();
    }
    void Status() => status.Text = Library.Progress.Length > 0 ? Library.Progress : Library.Items.Count > 0 ? $"{Library.Items.Count:N0} archivos" : "";
    void OnLibrary() { Status(); if (place.Page is not ("video" or "photo" or "queue")) { if (refresh is null) Draw(); else refresh(); } }

    // ---------- Páginas ----------

    UIElement Framed(string title, Func<string> about, UIElement body, params UIElement[] actions) => Framed(null, title, about, body, actions);
    UIElement Framed(FrameworkElement? art, string title, Func<string> about, UIElement body, params UIElement[] actions)
    {
        var h = Make.Text(title, 26, bold: true); h.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); h.TextTrimming = TextTrimming.CharacterEllipsis; var a = Make.Text("", 13, dim: true); var draw = refresh; refresh = () => { draw?.Invoke(); a.Text = about(); };
        foreach (var x in actions.OfType<FrameworkElement>()) x.VerticalAlignment = VerticalAlignment.Center; var head = Make.Sides(Make.Column(3, h, a), Make.Row(6, actions)); if (art is not null) { ((FrameworkElement)head.Children[0]).VerticalAlignment = VerticalAlignment.Bottom; DockPanel.SetDock(art, Dock.Left); foreach (FrameworkElement x in head.Children) x.VerticalAlignment = VerticalAlignment.Bottom; head = new() { Children = { art, head } }; } head.Margin = new(26, 0, 20, 14); var g = Make.Rows((Make.Auto, head), (Make.Star, body)); ((FrameworkElement)body).Margin = new(16, 0, 8, 0); return g;
    }
    static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n:N0} {many}";
    static UIElement Heading(string t) { var x = Make.Text(t, 15, bold: true); x.Margin = new(10, 14, 0, 6); return x; }

    UIElement Empty(string glyph, string title, string about, params UIElement[] actions)
    {
        var g = Make.Glyph(glyph, 42, "Dim"); var t = Make.Text(title, 18, bold: true); var a = Make.Text(about, 13, dim: true, wrap: true); a.TextAlignment = TextAlignment.Center; a.MaxWidth = 440; var r = Make.Row(8, actions); r.Margin = new(0, 8, 0, 0); var c = Make.Column(10, g, t, a, r);
        foreach (var x in new FrameworkElement[] { g, t, a, r }) x.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; c.Margin = new(0, 0, 0, 60); return c;
    }
    UIElement Welcome() => Empty("\uE8B2", "Tu música, tus vídeos y tus fotos", "Elige en qué carpetas mirar. NOVA solo las lee: no mueve, no renombra y no copia nada, y puedes quitarlas cuando quieras.",
        Make.Button("Usar Música, Vídeos e Imágenes", () => { Library.AddFolder(KnownFolders.All[5].Path, FolderKind.Music); Library.AddFolder(KnownFolders.All[4].Path, FolderKind.Auto); Library.AddFolder(KnownFolders.All[3].Path, FolderKind.Photos); Draw(); }, "Primary"), Make.Button("Elegir una carpeta…", AddFolder));
    void AddFolder() { if (Dialogs.PickFolder("Añadir una carpeta a la biblioteca") is { } f) { Library.AddFolder(f, FolderKind.Auto); Draw(); } }
    UIElement Nothing(string what) => App.Settings.Media.Folders.Count == 0 ? Welcome() : Library.Scanning ? Empty("\uE895", "Buscando…", "Irá apareciendo aquí según lo encuentre.") : Empty("\uE8B7", $"No hay {what}", "Si están en otra carpeta, añádela a la biblioteca.", Make.Button("Añadir una carpeta…", AddFolder));

    UIElement Start()
    {
        if (Library.Items.Count == 0 && App.Settings.Media.Folders.Count == 0 && Library.State.Played.Count == 0) return Welcome(); if (Library.Items.Count == 0) return Nothing("nada todavía");
        var w = Items(230, 186); refresh = () =>
        {
            var recent = Library.State.Played.OrderByDescending(p => p.Value.When).Take(60).Select(p => p.Key).ToList(); var seen = Library.Find(recent); var on = seen.Where(i => i.Kind != MediaKind.Song && Library.State.Played[i.Path].Position > 0).Take(8).ToList();
            w.Show(new[] { (Heading("Seguir viendo"), (IReadOnlyList<MediaItem>)on), (Heading("Reproducido hace poco"), [.. seen.Except(on).Take(12)]), (Heading("Lo más nuevo"), [.. Library.Items.Where(i => i.Kind != MediaKind.Photo).OrderByDescending(i => i.Modified).Take(12)]), (Heading("Últimas fotos"), [.. Library.Items.Where(i => i.Kind == MediaKind.Photo).OrderByDescending(i => i.Date).Take(12)]) }.Where(s => s.Item2.Count > 0).Select(s => ((UIElement?)s.Item1, s.Item2)));
        };
        return Framed("Inicio", () => "Lo último que has visto y lo último que ha llegado.", w);
    }

    /// <summary>Una cuadrícula que recuerda por dónde iba.</summary>
    Wall<T> Remember<T>(Wall<T> w) { w.Offset = place.Scroll; wall = w; return w; }
    Wall<MediaItem> Items(double width, double height) { Wall<MediaItem> w = null!; w = Remember(new Wall<MediaItem>(width, height, i => Cell(i, () => Open(i, w.All)))); return w; }

    UIElement Section(string title, MediaKind kind)
    {
        if (!Library.Items.Any(i => i.Kind == kind)) return Nothing(title.ToLower()); var w = Items(230, 186); int n = 0;
        refresh = () => { var l = query.Apply(Library.Items.Where(i => i.Kind == kind)); n = l.Count; w.Show((null, l)); }; return Framed(title, () => Count(n, "película", "películas"), w);
    }

    UIElement Tabs(string now, Action<string> set, params (string Id, string Name)[] tabs) => Make.Row(2, [.. tabs.Select(t => { var b = Make.Button(t.Name, () => { set(t.Id); place.Scroll = 0; Draw(); }, t.Id == now ? "Soft" : ""); b.Padding = new(12, 7, 12, 7); return b; })]);

    /// <summary>Fotos y vídeos propios: por meses o por carpetas.</summary>
    UIElement Dated(string title, MediaKind kind)
    {
        if (!Library.Items.Any(i => i.Kind == kind)) return Nothing(title.ToLower()); int n = 0; var tabs = Tabs(photoTab, t => photoTab = t, ("dates", "Por fecha"), ("folders", "Por carpeta")); bool photos = kind == MediaKind.Photo; string About() => photos ? Count(n, "foto", "fotos") : Count(n, "vídeo", "vídeos");
        if (photoTab == "folders")
        {
            var f = Remember(new Wall<IGrouping<string, MediaItem>>(210, 200, g => Cell(g.MaxBy(i => i.Date)!, Path.GetFileName(g.Key) is { Length: > 0 } name ? name : g.Key, Count(g.Count(), photos ? "foto" : "vídeo", photos ? "fotos" : "vídeos"), () => Go(new("folder", (g.Key, kind))), () => GroupMenu(g.Key, [.. g]), high: 140)));
            refresh = () => { var l = Library.Items.Where(i => i.Kind == kind).ToList(); n = l.Count; f.Show((null, [.. l.GroupBy(i => i.Folder).OrderBy(g => Path.GetFileName(g.Key), StringComparer.CurrentCultureIgnoreCase)])); }; return Framed(title, About, f, tabs);
        }
        var w = photos ? Items(150, 150) : Items(230, 186);
        refresh = () => { var l = query.Apply(Library.Items.Where(i => i.Kind == kind), MediaOrder.Newest); n = l.Count; w.Show(query.Order is null or MediaOrder.Newest or MediaOrder.Oldest ? l.GroupBy(i => (i.Date.Year, i.Date.Month)).Select(g => ((UIElement?)Heading(Month(g.First().Date)), (IReadOnlyList<MediaItem>)[.. g])) : [(null, l)]); }; return Framed(title, About, w, tabs);
    }
    static string Month(DateTime d) { var s = d.ToString("MMMM yyyy"); return char.ToUpper(s[0]) + s[1..]; }
    UIElement InFolder((string Path, MediaKind Kind) f)
    {
        var w = f.Kind == MediaKind.Photo ? Items(150, 150) : Items(230, 186); int n = 0; refresh = () => { var l = query.Apply(Library.Items.Where(i => i.Kind == f.Kind && i.Folder == f.Path), MediaOrder.Newest); n = l.Count; w.Show((null, l)); };
        return Framed(Path.GetFileName(f.Path) is { Length: > 0 } name ? name : f.Path, () => $"{f.Path}  ·  {n:N0}", w, Make.Button("Abrir la carpeta", () => App.OpenFiles(f.Path), "", "\uE8B7"));
    }

    static string AlbumKey(MediaItem i) => $"{i.By}\n{i.Album}";
    UIElement Music()
    {
        if (!Library.Items.Any(i => i.Kind == MediaKind.Song)) return Nothing("música"); int n = 0; var tabs = Tabs(musicTab, t => musicTab = t, ("albums", "Álbumes"), ("artists", "Artistas"), ("songs", "Canciones")); IEnumerable<MediaItem> Songs() => Library.Items.Where(i => i.Kind == MediaKind.Song); var mix = Make.Button("Mezclar todo", () => Player.Play(query.Apply(Songs()), 0, shuffle: true), "Primary", "\uE8B1"); string About() => Count(n, "canción", "canciones");
        if (musicTab == "songs") { var list = Rows(null); refresh = () => { var l = query.Apply(Songs()); n = l.Count; list.ItemsSource = l; }; return Framed("Música", About, list, tabs, mix); }
        bool artists = musicTab == "artists"; var w = Remember(new Wall<IGrouping<string, MediaItem>>(172, 226, g => { var i = g.First(); return artists ? Cell(i, g.Key.Length > 0 ? g.Key : "Sin artista", Count(g.Count(), "canción", "canciones"), () => Go(new("artist", g.Key)), () => GroupMenu(null, Ordered(g)), round: true, high: 160) : Cell(i, i.Album.Length > 0 ? i.Album : "Sin álbum", i.Album.Length == 0 ? Count(g.Count(), "canción", "canciones") : i.By, () => Go(new("album", g.Key)), () => GroupMenu(null, Ordered(g)), high: 166); }));
        refresh = () => { var l = Songs().ToList(); n = l.Count; w.Show((null, artists ? [.. l.GroupBy(i => i.By).OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)] : [.. l.GroupBy(i => i.Album.Length == 0 ? "" : AlbumKey(i)).OrderBy(g => g.Key.Length == 0).ThenBy(g => g.First().Album, StringComparer.CurrentCultureIgnoreCase)])); };
        return Framed("Música", About, w, tabs, mix);
    }
    static List<MediaItem> Ordered(IEnumerable<MediaItem> l) => [.. l.OrderBy(i => i.Album, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Disc).ThenBy(i => i.Track).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)];
    UIElement Album(string key)
    {
        var l = Ordered(Library.Items.Where(i => i.Kind == MediaKind.Song && (key.Length == 0 ? i.Album.Length == 0 : AlbumKey(i) == key))); if (l.Count == 0) return Nothing("canciones aquí"); var list = Rows(null, album: true); refresh = () => list.ItemsSource = l.ToList();
        var i = l[0]; var art = new Border { Width = 132, Height = 132, CornerRadius = new(12), Margin = new(0, 0, 20, 0) }; Covers.Into(art, i, 300, "\uE8D6"); return Framed(art, key.Length == 0 ? "Sin álbum" : i.Album, () => string.Join("  ·  ", new[] { key.Length == 0 ? "" : i.By, i.Year > 0 ? $"{i.Year}" : "", Count(l.Count, "canción", "canciones"), Long(l.Sum(x => x.Seconds)) }.Where(x => x.Length > 0)), list, PlayAll(l));
    }
    static UIElement[] PlayAll(IReadOnlyList<MediaItem> l) => [Make.Button("Mezclar", () => Player.Play(l, 0, shuffle: true), "", "\uE8B1"), Make.Button("Reproducir", () => Player.Play(l, 0, shuffle: false), "Primary", "\uE768")];
    UIElement Artist(string name) { var l = Ordered(Library.Items.Where(i => i.Kind == MediaKind.Song && i.By == name)); if (l.Count == 0) return Nothing("canciones aquí"); var list = Rows(null); refresh = () => list.ItemsSource = l.ToList(); return Framed(name.Length > 0 ? name : "Sin artista", () => $"{Count(l.Count, "canción", "canciones")}  ·  {Long(l.Sum(i => i.Seconds))}", list, PlayAll(l)); }

    UIElement Series()
    {
        if (!Library.Items.Any(i => i.Kind == MediaKind.Episode)) return Nothing("series"); int n = 0;
        var w = Remember(new Wall<IGrouping<string, MediaItem>>(230, 186, g => { var i = g.OrderBy(x => x.Season).ThenBy(x => x.Episode).First(); int seasons = g.Select(x => x.Season).Distinct().Count(); return Cell(i, i.Show.Length > 0 ? i.Show : "Sin nombre", $"{Count(seasons, "temporada", "temporadas")}  ·  {Count(g.Count(), "episodio", "episodios")}", () => Go(new("show", g.Key)), () => GroupMenu(i.Folder, InOrder(g))); }));
        refresh = () => { var l = Library.Items.Where(i => i.Kind == MediaKind.Episode).GroupBy(ShowKey).OrderBy(g => g.Key).ToList(); n = l.Count; w.Show((null, l)); }; return Framed("Series", () => Count(n, "serie", "series"), w);
    }
    static string ShowKey(MediaItem i) => Core.Quick.Fuzzy.Fold(i.Show); static List<MediaItem> InOrder(IEnumerable<MediaItem> l) => [.. l.OrderBy(i => i.Season).ThenBy(i => i.Episode)];
    static List<MediaItem> EpisodesOf(string show) => InOrder(Library.Items.Where(i => i.Kind == MediaKind.Episode && ShowKey(i) == show));
    UIElement Episodes(string show)
    {
        var l = EpisodesOf(show); if (l.Count == 0) return Nothing("episodios aquí"); var w = Items(230, 186); refresh = () => w.Show(EpisodesOf(show).GroupBy(i => i.Season).Select(g => ((UIElement?)Heading($"Temporada {g.Key}"), (IReadOnlyList<MediaItem>)[.. g])));
        // Lo siguiente: el que está a medias, o el que va detrás del último que se vio.
        var last = l.Where(i => Library.State.Played.ContainsKey(i.Path)).MaxBy(i => Library.State.Played[i.Path].When); var next = last is null ? l[0] : Library.State.Played[last.Path].Position > 0 ? last : l.ElementAtOrDefault(l.IndexOf(last) + 1) ?? l[0];
        return Framed(l[0].Show, () => Count(l.Count, "episodio", "episodios"), w, Make.Button(last is null ? "Empezar" : $"Seguir: T{next.Season} E{next.Episode}", () => Open(next, l), "Primary", "\uE768"));
    }

    UIElement Favorites()
    {
        if (Library.State.Favorites.Count == 0) return Empty("\uEB51", "Aún no tienes favoritos", "Pulsa el corazón de los mandos, o clic derecho sobre cualquier cosa, y la tendrás aquí."); var w = Items(230, 186); int n = 0;
        refresh = () => { var l = Library.Find(Library.State.Favorites); n = l.Count; w.Show(Kinds.Select(k => ((UIElement?)Heading(k.Name), (IReadOnlyList<MediaItem>)[.. l.Where(i => i.Kind == k.Kind)])).Where(s => s.Item2.Count > 0)); }; return Framed("Favoritos", () => Count(n, "elemento", "elementos"), w);
    }

    /// <summary>La búsqueda: dentro de la sección en la que se está, o en todo desde Inicio.</summary>
    UIElement Found()
    {
        MediaKind[]? only = place.Page switch { "music" or "album" or "artist" => [MediaKind.Song], "movies" => [MediaKind.Movie], "series" or "show" => [MediaKind.Episode], "videos" => [MediaKind.Video], "photos" => [MediaKind.Photo], "folder" => [(((string, MediaKind))place.Arg!).Item2], _ => null }; int n = 0; var w = Items(230, 186);
        refresh = () => { var l = query.Apply(Library.Items.Where(i => only is null || only.Contains(i.Kind))); n = l.Count; w.Show(Kinds.Select(k => ((UIElement?)Heading(k.Name), (IReadOnlyList<MediaItem>)[.. l.Where(i => i.Kind == k.Kind)])).Where(s => s.Item2.Count > 0)); };
        return Framed(query.Text.Trim().Length > 0 ? $"«{query.Text.Trim()}»" : "Con los filtros elegidos", () => n == 0 ? "No hay nada que encaje." : Count(n, "resultado", "resultados"), w, only is null ? Make.Button("Quitar filtros", Clear, "") : Make.Button("Buscar en todo", () => { place = new("home"); behind.Clear(); Draw(); }));
    }
    void Clear() { typing.Stop(); query = new(); search.Clear(); typing.Stop(); Draw(); }
    ContextMenu FilterMenu()
    {
        void Set(MediaQuery q) { query = q; place.Scroll = 0; Draw(); } MenuItem Length(string name, double min, double max) => Make.Item(name, () => Set(query with { Min = min, Max = max }), check: query.Min == min && query.Max == max); MenuItem Since(string name, DateTime? from) => Make.Item(name, () => Set(query with { Since = from }), check: query.Since == from); MenuItem By(string name, MediaOrder? o) => Make.Item(name, () => Set(query with { Order = o }), check: query.Order == o); var today = DateTime.Today;
        return Make.Menu(Make.Sub("Duración", "\uE916", Length("Cualquiera", 0, 0), Length("Menos de 10 minutos", 0, 600), Length("De 10 minutos a 1 hora", 600, 3600), Length("Más de 1 hora", 3600, 0)), Make.Sub("Fecha", "\uE787", Since("Cualquiera", null), Since("Última semana", today.AddDays(-7)), Since("Último mes", today.AddMonths(-1)), Since("Último año", today.AddYears(-1))),
            Make.Sub("Ordenar por", "\uE8CB", By("Lo normal en cada sección", null), By("Nombre", MediaOrder.Name), By("Más nuevo", MediaOrder.Newest), By("Más antiguo", MediaOrder.Oldest), By("Más largo", MediaOrder.Longest), By("Más corto", MediaOrder.Shortest), By("Más grande", MediaOrder.Largest)), new Separator(), Make.Item("Quitar filtros", Clear, "\uE711", enabled: query != new MediaQuery()));
    }

    // ---------- Piezas ----------

    internal static string GlyphOf(MediaKind k) => k switch { MediaKind.Song => "\uE8D6", MediaKind.Photo => "\uEB9F", MediaKind.Episode => "\uE7F4", MediaKind.Movie => "\uE8B2", _ => "\uE714" };
    internal static string Time(double s) { var t = TimeSpan.FromSeconds(double.IsFinite(s) ? Math.Max(0, s) : 0); return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : t.ToString(@"m\:ss"); }
    static string Long(double s) { var t = TimeSpan.FromSeconds(s); return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{Math.Max(1, (int)Math.Round(t.TotalMinutes))} min"; }

    FrameworkElement Cell(MediaItem i, Action run) => i.Kind == MediaKind.Photo ? Cell(i, "", "", run, () => MenuFor([i])) : Cell(i, i.Title, i.Subtitle, run, () => MenuFor([i]), own: true);
    static FrameworkElement Cell(MediaItem i, string title, string about, Action run, Func<ContextMenu> menu, bool round = false, bool own = false, double high = 126)
    {
        var art = new Border { CornerRadius = new(round ? 200 : 10) }; Covers.Into(art, i, title.Length == 0 ? 256 : 320, GlyphOf(i.Kind)); var top = new Grid { Height = title.Length == 0 ? 138 : high, Children = { art } };
        if (round) { art.Width = high; art.HorizontalAlignment = HorizontalAlignment.Center; }
        if (own && i.Seconds > 0) { var t = Make.Text(Time(i.Seconds), 11); t.Foreground = Brushes.White; top.Children.Add(new Border { Child = t, Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), CornerRadius = new(5), Padding = new(5, 1, 5, 2), Margin = new(0, 0, 6, 8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom }); }
        if (own && Library.State.Played.TryGetValue(i.Path, out var p) && p.Position > 0 && i.Seconds > 0) { var done = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(8, 0, 8, 3) }; double k = Math.Clamp(p.Position / i.Seconds, 0.02, 1); done.ColumnDefinitions.Add(new() { Width = new(k, GridUnitType.Star) }); done.ColumnDefinitions.Add(new() { Width = new(1 - k, GridUnitType.Star) }); done.Children.Add(new Border { CornerRadius = new(2) }.Res(Border.BackgroundProperty, "Accent")); top.Children.Add(done); }
        var b = Make.Button(title.Length > 0 ? title : i.Title, run, ""); b.Padding = new(title.Length == 0 ? 3 : 8); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.VerticalContentAlignment = VerticalAlignment.Stretch; b.ContextMenu = new(); b.ContextMenuOpening += (_, e) => { e.Handled = true; var m = menu(); m.PlacementTarget = b; m.IsOpen = true; };
        if (title.Length == 0) { b.Content = top; return b; }
        var name = Make.Text(title, 13, bold: true); var sub = Make.Text(about, 12, dim: true); foreach (var t in new[] { name, sub }) { t.TextTrimming = TextTrimming.CharacterEllipsis; if (round) t.TextAlignment = TextAlignment.Center; } name.Margin = new(1, 7, 1, 0); sub.Margin = new(1, 1, 1, 0); b.Content = Make.Column(0, top, name, sub); b.ToolTip = title; return b;
    }

    /// <summary>Canciones en filas. Doble clic o Intro reproduce desde ahí.</summary>
    ListBox Rows(Playlist? list, bool album = false, bool queue = false)
    {
        UIElement Row(MediaItem i)
        {
            var g = new Grid { Height = 40 }; foreach (var w in new[] { 46.0, -3, -2, 76 }) g.ColumnDefinitions.Add(new() { Width = w > 0 ? new(w) : new(-w, GridUnitType.Star) }); bool now = i == Player.Current; UIElement first; if (album && !now) { var t = Make.Text(i.Track > 0 ? $"{i.Track}" : "·", 13, dim: true); t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; first = t; } else if (now) { var s = Make.Glyph("\uE995", 15, "Accent"); s.HorizontalAlignment = HorizontalAlignment.Center; first = s; } else { var c = new Border { Width = 36, Height = 36, CornerRadius = new(6), HorizontalAlignment = HorizontalAlignment.Left }; Covers.Into(c, i, 96, GlyphOf(i.Kind)); ((TextBlock?)c.Child)?.SetValue(TextBlock.FontSizeProperty, 14.0); first = c; }
            var title = Make.Text(i.Title, 13, bold: now); if (now) title.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); var who = Make.Text(i.Kind == MediaKind.Song ? i.Artist : i.Subtitle, 12, dim: true); var words = who.Text.Length > 0 ? (FrameworkElement)Make.Column(0, title, who) : title; words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new(0, 0, 14, 0); Grid.SetColumn(words, 1); var al = Make.Text(album ? "" : i.Album, 12.5, dim: true); al.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(al, 2); foreach (var t in new[] { title, who, al }) t.TextTrimming = TextTrimming.CharacterEllipsis;
            var time = Make.Text(i.Seconds > 0 ? Time(i.Seconds) : "", 12, dim: true); time.VerticalAlignment = VerticalAlignment.Center; var end = Make.Row(8, Library.IsFavorite(i) ? Make.Glyph("\uEB52", 11, "Accent") : new Border(), time); end.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(end, 3); foreach (var x in new[] { first, words, al, end }) g.Children.Add(x); return g;
        }
        var l = new LazyList<MediaItem>(Row, i => $"{i.Title}, {i.Artist}") { SelectionMode = SelectionMode.Extended, Background = Brushes.Transparent }; AutomationProperties.SetName(l, "Canciones");
        void Run() { if (l.SelectedItem is not MediaItem i) return; if (queue) Player.Jump(l.SelectedIndex); else Open(i, [.. l.Items.Cast<MediaItem>()], l.SelectedIndex); }
        l.MouseDoubleClick += (_, e) => { if (ItemsControl.ContainerFromElement(l, (DependencyObject)e.OriginalSource) is not null) Run(); };
        l.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Run(); e.Handled = true; } else if (e.Key == Key.Delete && (list is not null || queue)) { Remove(); e.Handled = true; } else if (list is not null && (Keyboard.Modifiers & ModifierKeys.Alt) != 0 && e.SystemKey is Key.Up or Key.Down) { Shift(e.SystemKey == Key.Up ? -1 : 1); e.Handled = true; } };
        void Remove() { var at = l.SelectedItems.Cast<MediaItem>().Select(l.Items.IndexOf).OrderDescending().ToList(); foreach (int n in at) if (queue) Player.RemoveAt(n); else list!.Paths.Remove(((MediaItem)l.Items[n]).Path); if (!queue) Library.Touch(); }
        void Shift(int by) { if (l.SelectedItem is not MediaItem i) return; int from = list!.Paths.IndexOf(i.Path), to = from + by; if (from < 0 || to < 0 || to >= list.Paths.Count) return; list.Paths.RemoveAt(from); list.Paths.Insert(to, i.Path); Library.Touch(); l.SelectedIndex = to; }
        l.ContextMenu = new(); l.ContextMenuOpening += (_, e) =>
        {
            e.Handled = true; List<MediaItem> sel = [.. l.SelectedItems.Cast<MediaItem>()]; if (sel.Count == 0) return; var m = MenuFor(sel);
            if (list is not null) { m.Items.Insert(0, Make.Item("Quitar de esta lista", Remove, "\uE738", "Supr")); m.Items.Insert(1, Make.Item("Subir", () => Shift(-1), "\uE74A", "Alt+Arriba", sel.Count == 1)); m.Items.Insert(2, Make.Item("Bajar", () => Shift(1), "\uE74B", "Alt+Abajo", sel.Count == 1)); m.Items.Insert(3, new Separator()); } else if (queue) { m.Items.Insert(0, Make.Item("Quitar de la cola", Remove, "\uE738", "Supr")); m.Items.Insert(1, new Separator()); }
            m.PlacementTarget = l; m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; m.IsOpen = true;
        };
        return l;
    }

    // ---------- Listas ----------

    UIElement List(Playlist p)
    {
        var l = Library.Find(p.Paths); if (l.Count == 0) return Empty("\uE90B", p.Name, "Está vacía. Añade canciones o vídeos con clic derecho, «Añadir a una lista».", Make.Button("Eliminar la lista", () => Delete(p)));
        var list = Rows(p); refresh = () => { if (!Library.State.Lists.Contains(p)) { Home("home"); return; } l = Library.Find(p.Paths); if (l.Count == 0) { Draw(); return; } list.ItemsSource = l; }; int lost = p.Paths.Count - l.Count;
        return Framed(p.Name, () => $"{Count(l.Count, "elemento", "elementos")}  ·  {Long(l.Sum(i => i.Seconds))}" + (lost > 0 ? $"  ·  {Count(lost, "no se encuentra", "no se encuentran")}" : ""), list, [Make.Icon("\uE712", "Más", () => ListMenu(p).IsOpen = true), .. PlayAll(l)]);
    }
    ContextMenu ListMenu(Playlist p) => Make.Menu(Make.Item("Reproducir", () => Player.Play(Library.Find(p.Paths), 0, shuffle: false), "\uE768"), Make.Item("Mezclar", () => Player.Play(Library.Find(p.Paths), 0, shuffle: true), "\uE8B1"), new Separator(), Make.Item("Cambiar nombre…", () => { if (Dialogs.Prompt(this, "Cambiar nombre", "Nombre de la lista:", p.Name)?.Trim() is { Length: > 0 } n) { p.Name = n; Library.Touch(); Draw(); } }, "\uE8AC"), Make.Item("Eliminar la lista…", () => Delete(p), "\uE74D"));
    void Delete(Playlist p) { if (!Dialogs.Confirm(this, $"¿Eliminar «{p.Name}»?", "Se borra la lista. Los archivos se quedan donde están.", "Eliminar")) return; Library.State.Lists.Remove(p); if (place.Arg == p) place = new("home"); Library.Touch(); Draw(); }
    void NewList(IReadOnlyList<MediaItem> with) { if (Dialogs.Prompt(this, "Lista nueva", "Ponle un nombre:")?.Trim() is not { Length: > 0 } n) return; var p = new Playlist { Name = n, Paths = [.. with.Select(i => i.Path)] }; Library.State.Lists.Add(p); Library.Touch(); DrawNav(); }

    UIElement Queue()
    {
        if (Player.Current is null) return Empty("\uE90B", "No suena nada", "Lo que pongas a reproducir saldrá aquí."); var list = Rows(null, queue: true); refresh = () => { list.ItemsSource = Player.Queue.ToList(); }; Dispatcher.BeginInvoke(() => { if (Player.Current is { } i) list.ScrollIntoView(i); }, DispatcherPriority.Loaded);
        return Framed("Lo que suena", () => $"{Player.Index + 1} de {Player.Queue.Count:N0}  ·  {Long(Player.Queue.Sum(i => i.Seconds))}", list, Make.Button("Guardar como lista…", () => NewList(Player.Queue), "", "\uE74E"));
    }

    // ---------- Menús ----------

    ContextMenu GroupMenu(string? folder, List<MediaItem> l) => l.Count > 0 && l[0].Kind == MediaKind.Photo ? Make.Menu(Make.Item("Abrir la carpeta en NOVA Files", () => App.OpenFiles(folder), "\uE8B7")) : Make.Menu([Make.Item("Reproducir", () => Player.Play(l, 0, shuffle: false), "\uE768"), l[0].Kind == MediaKind.Song ? Make.Item("Mezclar", () => Player.Play(l, 0, shuffle: true), "\uE8B1") : null, .. QueueItems(l), folder is null ? null : new Separator(), folder is null ? null : Make.Item("Abrir la carpeta en NOVA Files", () => App.OpenFiles(folder), "\uE8B7")]);
    object[] QueueItems(IReadOnlyList<MediaItem> l) => [Make.Item("Reproducir a continuación", () => Player.Enqueue(l, next: true), "\uE893"), Make.Item("Añadir a la cola", () => Player.Enqueue(l, next: false), "\uE948"), Make.Sub("Añadir a una lista", "\uE90B", [.. Library.State.Lists.Select(p => Make.Item(p.Name, () => { p.Paths.AddRange(l.Select(i => i.Path).Except(p.Paths).ToList()); Library.Touch(); })), Make.Item("Lista nueva…", () => NewList(l), "\uE710")])];
    ContextMenu MenuFor(IReadOnlyList<MediaItem> l)
    {
        var i = l[0]; bool photo = i.Kind == MediaKind.Photo, fav = l.All(Library.IsFavorite), half = l.Count == 1 && Library.State.Played.TryGetValue(i.Path, out var p) && p.Position > 0; string[] paths = [.. l.Select(x => x.Path)];
        return Make.Menu([Make.Item(photo ? "Ver" : "Reproducir", () => { if (photo) Open(i, l); else Player.Play(l); }, photo ? "\uE890" : "\uE768"), half ? Make.Item("Reproducir desde el principio", () => { Library.State.Played[i.Path].Position = 0; Player.Play(l); }, "\uE72C") : null, .. photo ? [] : QueueItems(l), new Separator(),
            Make.Item(fav ? "Quitar de favoritos" : "Añadir a favoritos", () => { foreach (var x in l) if (Library.IsFavorite(x) == fav) Library.ToggleFavorite(x); }, fav ? "\uEB52" : "\uEB51"), half ? Make.Item("Quitar de «Seguir viendo»", () => { Library.State.Played[i.Path].Position = 0; Library.Touch(); }, "\uE8BB") : null, new Separator(),
            Make.Item("Convertir a otro formato…", () => Toolbox.Open("convert", new(paths)), "\uE8AF"), l.Count == 1 ? Make.Item("Abrir con su programa", () => Launch.Open(i.Path), "\uE8A7") : null, l.Count == 1 ? Make.Item("Abrir su carpeta en NOVA Files", () => App.OpenFiles(i.Folder), "\uE8B7") : null, l.Count == 1 ? Make.Item("Propiedades", () => Launch.Properties(i.Path), "\uE946") : null]);
    }
    internal ContextMenu PhotoMenu(MediaItem i) => MenuFor([i]);

    // ---------- Reproducir ----------

    int startPhoto;
    void Open(MediaItem i, IReadOnlyList<MediaItem> among, int at = -1)
    {
        if (i.Kind == MediaKind.Photo) { var photos = among.Where(x => x.Kind == MediaKind.Photo).ToList(); startPhoto = Math.Max(0, photos.IndexOf(i)); Go(new("photo", photos)); }
        else if (i.Kind == MediaKind.Song) { var songs = at >= 0 ? among : [.. among.Where(x => x.Kind == MediaKind.Song)]; Player.Play(songs, at >= 0 ? at : Math.Max(0, songs.ToList().IndexOf(i))); }
        else if (i.Kind == MediaKind.Episode) { var all = EpisodesOf(ShowKey(i)); if (all.Contains(i)) Player.Play(all, all.IndexOf(i)); else Player.Play([i]); }
        else if (at >= 0) Player.Play(among, at); else Player.Play([i]);
    }
    /// <summary>Reproduce archivos cualesquiera, estén o no en la biblioteca. Una foto suelta se abre con las de su carpeta.</summary>
    public static async void Play(string[] paths)
    {
        var w = App.ShowOne(() => new MediaWindow()); await Library.LoadAsync(); var l = await Task.Run(() => Library.Find(paths)); if (l.Count == 0) { Dialogs.Error(w, "No se puede abrir aquí", "NOVA no reconoce ese formato, o el archivo ya no está."); return; }
        if (l.All(i => i.Kind == MediaKind.Photo)) { var around = l; if (l.Count == 1) around = await Task.Run(() => { var known = Library.Items.DistinctBy(i => i.Path).ToDictionary(i => i.Path); return MediaRules.Classify([.. DirectoryLister.List(l[0].Folder).Where(f => FileKinds.Of(f.Name) == FileKind.Image)], FolderKind.Photos, DateTime.UtcNow).Select(i => i.Path == l[0].Path ? l[0] : known.GetValueOrDefault(i.Path) ?? i).OrderBy(i => i.Path, StringComparer.CurrentCultureIgnoreCase).ToList(); }); w.place = new("home"); w.behind.Clear(); w.Open(l[0], around); }
        else Player.Play(l, 0, shuffle: false);
    }
    void Dropped(string[] paths)
    {
        var folders = paths.Where(Directory.Exists).ToList(); if (folders.Count > 0) { if (Dialogs.Confirm(this, folders.Count == 1 ? $"¿Añadir «{Path.GetFileName(folders[0])}» a la biblioteca?" : $"¿Añadir {folders.Count} carpetas a la biblioteca?", "NOVA mirará qué hay dentro. No se mueve ni se copia nada.", "Añadir")) { foreach (var f in folders) Library.AddFolder(f, FolderKind.Auto); Draw(); } return; }
        Play(paths);
    }

    void OnPlayer()
    {
        if (playing != Player.Current) { playing = Player.Current; if (!Player.IsVideo && place.Page == "video") { SetFullscreen(false); Back(); } }
        if (Player.IsVideo && Player.Playing && place.Page != "video") Go(new("video"));
        if (place.Page == "video") { video?.Attach(); if (video is not null && video.Visibility == Visibility.Visible != (Player.Error is null)) Draw(); } else if (place.Page == "queue") Draw(); else if (refresh is not null && page.IsLoaded && playing is { Kind: MediaKind.Song } && musicRows != playing) refresh(); musicRows = playing; Chrome();
    }
    MediaItem? musicRows;
    void OnEnded() { if (place.Page == "video") { SetFullscreen(false); Back(); } }
    internal void ShowPlaying() { if (Player.IsVideo) Go(new("video")); else Go(new("queue")); }
    internal void ShowQueue() { SetFullscreen(false); if (place.Page == "queue") Back(); else Go(new("queue")); }
    internal void ToggleFullscreen() { if (place.Page is not ("video" or "photo")) { if (!Player.IsVideo) return; Go(new("video")); } SetFullscreen(!IsFullscreen); }

    UIElement Video()
    {
        if (Player.Current is not { } i) return Empty("\uE714", "No hay ningún vídeo", "Elige uno en la biblioteca.");
        video = new() { Visibility = Player.Error is null ? Visibility.Visible : Visibility.Collapsed }; video.DoubleClicked += ToggleFullscreen; video.Clicked += () => { Activate(); Keyboard.Focus(this); Player.Toggle(); overlay?.Wake(); }; video.RightClicked += () => { var m = MenuFor([i]); m.PlacementTarget = this; m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; m.IsOpen = true; }; video.Wheel += d => { Player.Volume += d > 0 ? 0.05 : -0.05; Redraw(); };
        var g = new Grid { Background = Brushes.Black, Children = { video } }; if (Player.Error is { } why) { g.Background = null; g.Children.Add(Empty("\uE783", "No se puede reproducir", why, Make.Button("Abrir con otro programa", () => Launch.Open(i.Path), "Primary"), Make.Button("Volver", Back))); return g; }
        var v = video; v.Loaded += (_, _) => { if (overlay is not null || v != video) return; overlay = new(this, v, new PlayerBar(this)); overlay.Place(); overlay.Show(); overlay.Place(); overlay.Full = IsFullscreen; }; return g;
    }
    void Redraw() { ((PlayerBar)bar.Child).Draw(); overlay?.Wake(); }

    // ---------- Teclado ----------

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e); if (e.Handled) return; var key = e.Key == Key.System ? e.SystemKey : e.Key; bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0, writing = e.OriginalSource is TextBox, video = place.Page == "video"; var photo = page.Content as PhotoView; e.Handled = true;
        if (key == Key.Escape) { if (writing && search.Text.Length > 0) { search.Clear(); return; } if (IsFullscreen) SetFullscreen(false); else if (video || photo is not null) Back(); else if (behind.Count > 0) Back(); else e.Handled = false; return; }
        if (alt && key == Key.Left || key == Key.BrowserBack) { Back(); return; } if (ctrl && key == Key.F) { if (video || photo is not null) Back(); search.Focus(); search.SelectAll(); return; } if (key == Key.F5) { _ = Library.RefreshAsync(true); return; } if (writing || ctrl || alt) { e.Handled = false; return; }
        if (photo is not null && photo.HandleKey(key)) return;
        switch (key)
        {
            case Key.F or Key.F11 when video || photo is not null: ToggleFullscreen(); break;
            case Key.Space when Player.Current is not null && (video || Keyboard.FocusedElement is not Button): Player.Toggle(); overlay?.Wake(); break;
            case Key.M when Player.Current is not null: Player.Muted ^= true; break;
            case Key.Left when video: Player.Seek(Player.Position - 10); overlay?.Wake(); break; case Key.Right when video: Player.Seek(Player.Position + 10); overlay?.Wake(); break;
            case Key.Up when video: Player.Volume += 0.05; Redraw(); break; case Key.Down when video: Player.Volume -= 0.05; Redraw(); break;
            case Key.N when video: Player.Next(); break; case Key.P when video: Player.Previous(); break; default: e.Handled = false; break;
        }
    }
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.XButton1) { Back(); e.Handled = true; } base.OnPreviewMouseDown(e); }
}
