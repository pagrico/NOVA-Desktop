using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Archives;
using Nova.Core.Files;

namespace Nova.App.Files;


/// <summary>Una carpeta abierta: navegación, lista y búsqueda. Las acciones sobre archivos están en FilePane.Actions.cs.</summary>
public partial class FilePane : UserControl
{
    public const string HomePath = "nova:inicio", BinPath = "nova:papelera";

    readonly Stack<string> back = new(), forward = new();
    readonly DispatcherTimer filterTimer = new() { Interval = TimeSpan.FromMilliseconds(90) }, refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly Button backButton, forwardButton, upButton;
    CancellationTokenSource loading = new();
    FileSystemWatcher? watcher;
    FolderContext context = new();
    List<FileEntry> entries = [];
    List<DeletedItem> deleted = [];
    Dictionary<string, FileItem> itemsByPath = new(StringComparer.OrdinalIgnoreCase);
    bool searching;
    SortKey sortKey = SortKey.Name; bool descending;

    public string Location { get; private set; } = "";
    public FileView View { get; private set; } = App.Settings.Files.View;
    public string? ArchiveFile { get; private set; }
    public string ArchiveInner { get; private set; } = "";
    public bool IsBin => Location == BinPath;
    public bool IsHome => Location == HomePath;
    /// <summary>Carpeta real del disco en la que se puede escribir.</summary>
    public bool IsRealFolder => !IsHome && !IsBin && ArchiveFile is null;
    public double IconSize => View == FileView.Compact ? 16 : 22;
    public event Action? LocationChanged, SelectionChanged;
    public event Action<string>? OpenInNewTab;

    public FilePane()
    {
        InitializeComponent();
        NavButtons.Children.Add(backButton = Make.Icon("\uE72B", "Atrás (Alt+←)", GoBack));
        NavButtons.Children.Add(forwardButton = Make.Icon("\uE72A", "Adelante (Alt+→)", GoForward));
        NavButtons.Children.Add(upButton = Make.Icon("\uE74A", "Subir un nivel (Alt+↑)", GoUp));
        NavButtons.Children.Add(Make.Icon("\uE72C", "Actualizar (F5)", () => _ = ReloadAsync()));
        SearchBox.ToolTip = "Combina filtros:  informe  *.pdf  ext:docx,pdf  size:>10mb  date:30d  date:>2025-01-31  type:imagen  content:\"texto\"\nIntro busca también en las subcarpetas.";
        filterTimer.Tick += (_, _) => { filterTimer.Stop(); if (!searching || SearchBox.Text.Length == 0) { if (searching) _ = ReloadAsync(); else _ = RebuildAsync(); } };
        refreshTimer.Tick += (_, _) => { refreshTimer.Stop(); _ = ReloadAsync(quiet: true); };
        SearchBox.TextChanged += (_, _) => { filterTimer.Stop(); filterTimer.Start(); };
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { _ = SearchAsync(); e.Handled = true; }
            else if (e.Key == Key.Escape) { SearchBox.Clear(); List.Focus(); e.Handled = true; }
            else if (e.Key == Key.Down && List.Items.Count > 0) { FocusItem(0); e.Handled = true; }
        };
        CrumbHost.MouseLeftButtonDown += (_, e) => { if (e.Source == CrumbHost || e.Source == Crumbs) EditAddress(); };
        AddressBox.LostKeyboardFocus += (_, _) => { if (!SuggestList.IsKeyboardFocusWithin) EndAddress(); };
        AddressBox.TextChanged += (_, _) => _ = SuggestAsync();
        AddressBox.PreviewKeyDown += AddressKey;
        SuggestList.PreviewMouseLeftButtonUp += (_, _) => { if (SuggestList.SelectedItem is string s) { EndAddress(); Navigate(s); } };
        List.SelectionChanged += (_, _) => { UpdateStatus(); SelectionChanged?.Invoke(); };
        List.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler((_, e) => { if (e.OriginalSource is GridViewColumnHeader { Tag: SortKey k }) SortBy(k); }));
        List.SizeChanged += (_, _) => FitColumns();
        SizeChanged += (_, _) => FitAddress();
        IsVisibleChanged += (_, _) => { if (IsVisible && pendingLocation is { } p) { pendingLocation = null; Navigate(p); } };
        Theme.Changed += OnTheme;
        HookActions();
        ApplyView();
    }

    public void Close() { Theme.Changed -= OnTheme; loading.Cancel(); measuring.Cancel(); trip++; context.Alive = false; watcher?.Dispose(); }
    void OnTheme() { if (IsHome) Home.Content = HomeView.Build(this); else _ = RebuildAsync(recreate: true); }

    // ---------- Navegación ----------

    string? pendingLocation;
    /// <summary>Pestaña restaurada: no lee el disco hasta que se muestra.</summary>
    public void NavigateLater(string path) { Location = path; if (IsVisible) Navigate(path); else pendingLocation = path; }

    public void Navigate(string path) => _ = NavigateAsync(path, record: true);
    public void GoBack() { if (back.TryPop(out var p)) { forward.Push(Location); _ = NavigateAsync(p, false); } }
    public void GoForward() { if (forward.TryPop(out var p)) { back.Push(Location); _ = NavigateAsync(p, false); } }
    public void GoUp()
    {
        if (IsHome) return;
        var from = Location;
        var parent = IsBin ? null : Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Location));
        _ = NavigateAsync(string.IsNullOrEmpty(parent) ? HomePath : parent, true, select: from);
    }

    int trip;
    async Task NavigateAsync(string path, bool record, string? select = null)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (path.Length == 2 && path[1] == ':') path += "\\";
        int mine = ++trip; bool slow = !path.StartsWith("nova:") && NetPath.Slow(path), file = false, folder = true;
        if (slow)
        {
            // Mientras contesta el otro equipo se puede seguir usando la ventana; ir a otro sitio lo cancela.
            Busy.Visibility = Visibility.Visible; (file, folder) = await Task.Run(() => (File.Exists(path), Directory.Exists(path))); if (mine != trip) return; Busy.Visibility = Visibility.Hidden;
        }
        else if (!path.StartsWith("nova:")) (file, folder) = (File.Exists(path), Directory.Exists(path));
        if (file && !ArchivePath.HasArchiveExtension(path)) { folder = true; select = path; path = Path.GetDirectoryName(path)!; }
        if (record && Location.Length > 0 && !Location.Equals(path, StringComparison.OrdinalIgnoreCase)) { back.Push(Location); forward.Clear(); }
        Location = path;
        searching = false;
        SearchBox.Text = "";
        filterTimer.Stop();
        ArchiveFile = null; ArchiveInner = ""; measuring.Cancel();
        if (!folder && ArchivePath.TrySplit(path, out var a, out var inner)) { ArchiveFile = a; ArchiveInner = inner; }
        Recall(); BuildCrumbs();
        backButton.IsEnabled = back.Count > 0; forwardButton.IsEnabled = forward.Count > 0; upButton.IsEnabled = !IsHome;
        ApplyView();
        LocationChanged?.Invoke();
        Home.Visibility = IsHome ? Visibility.Visible : Visibility.Collapsed;
        List.Visibility = IsHome ? Visibility.Collapsed : Visibility.Visible;
        if (IsHome) { StopWatching(); loading.Cancel(); entries = []; List.ItemsSource = null; Empty.Visibility = Visibility.Collapsed; Home.Content = HomeView.Build(this); Status.Text = ""; Busy.Visibility = Visibility.Hidden; return; }
        List.ItemsSource = null;
        await ReloadAsync(select: select); if (mine != trip) return;
        if (IsRealFolder && folder) App.RememberRecent(path);
        if (folder || ArchiveFile is not null) await WatchAsync(slow);
    }

    public async Task ReloadAsync(bool quiet = false, string? select = null)
    {
        if (IsHome) { Home.Content = HomeView.Build(this); return; }
        if (searching) return; // los resultados no se recalculan solos: moverían la lista bajo el ratón
        loading.Cancel();
        var cts = loading = new CancellationTokenSource();
        var busy = Task.Delay(180, cts.Token).ContinueWith(_ => Busy.Visibility = Visibility.Visible, cts.Token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
        string location = Location, inner = ArchiveInner; var archive = ArchiveFile;
        try
        {
            List<FileEntry> loaded;
            if (IsBin)
            {
                deleted = await RecycleBin.ListAsync();
                loaded = [.. deleted.Select(d => new FileEntry(d.BinPath, d.Name, d.IsFolder, d.Size, d.Deleted, 0))];
            }
            else if (archive is not null)
            {
                var items = await ArchiveSession.ItemsAsync(Window.GetWindow(this), archive, cts.Token);
                if (items is null) { if (!cts.IsCancellationRequested) GoUp(); return; }
                loaded = ArchiveService.Children(archive, items, inner);
            }
            else loaded = await Task.Run(() => DirectoryLister.List(location).ToList(), cts.Token);
            if (cts.IsCancellationRequested) return;
            if (quiet && loaded.SequenceEqual(entries)) return;
            entries = loaded; _ = FreeAsync();
            await RebuildAsync(recreate: !quiet, select);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (cts.IsCancellationRequested) return;
            entries = []; List.ItemsSource = null;
            ShowEmpty("\uE783", ex is UnauthorizedAccessException ? "No tienes permiso para abrir esta carpeta." : ex is DirectoryNotFoundException ? "Esta carpeta ya no existe o la unidad se ha desconectado." : ex.Message);
            Status.Text = "";
        }
        finally { if (loading == cts) { cts.Cancel(); Busy.Visibility = Visibility.Hidden; } }
    }

    async Task WatchAsync(bool slow)
    {
        StopWatching(); int mine = trip;
        var target = IsRealFolder ? Location : ArchiveFile is not null ? Path.GetDirectoryName(ArchiveFile) : null;
        if (target is null) return;
        try
        {
            var made = slow ? await Task.Run(() => new FileSystemWatcher(target)) : new FileSystemWatcher(target); if (mine != trip) { made.Dispose(); return; }
            watcher = made; (made.NotifyFilter, made.Filter) = (NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite, ArchiveFile is not null ? Path.GetFileName(ArchiveFile) : "*.*");
            void Changed(object s, FileSystemEventArgs e) => Dispatcher.BeginInvoke(() => { if (!refreshTimer.IsEnabled) refreshTimer.Start(); });
            watcher.Created += Changed; watcher.Deleted += Changed; watcher.Changed += Changed; watcher.Renamed += (s, e) => Changed(s, e);
            if (slow) await Task.Run(() => made.EnableRaisingEvents = true); else made.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or ObjectDisposedException) { if (mine == trip) StopWatching(); } // algunas rutas de red no avisan de cambios: queda F5
    }
    void StopWatching() { watcher?.Dispose(); watcher = null; }

    // ---------- Lista ----------

    async Task RebuildAsync(bool recreate = false, string? select = null)
    {
        SearchQuery query;
        try { query = SearchQuery.Parse(searching ? "" : SearchBox.Text); SearchBox.ToolTip ??= null; }
        catch (FormatException ex) { Status.Text = ex.Message; return; }
        var selected = select is not null ? [select] : List.SelectedItems.Cast<FileItem>().Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        double scroll = Scroller?.VerticalOffset ?? 0;
        if (recreate)
        {
            context.Alive = false;
            bool tiles = View is FileView.Icons or FileView.Gallery;
            context = new() { Real = ArchiveFile is null, Thumbnails = tiles, Pixels = View == FileView.Gallery ? 256 : tiles ? 96 : 48, ShowExtensions = App.Settings.Files.ShowExtensions };
            itemsByPath = new(StringComparer.OrdinalIgnoreCase);
        }
        var (source, ctx, cache, hidden, key, desc) = (entries, context, itemsByPath, App.Settings.Files.ShowHidden || IsBin, sortKey, descending);
        var result = await Task.Run(() =>
        {
            var list = new List<FileItem>(source.Count);
            var next = new Dictionary<string, FileItem>(source.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var e in source)
            {
                // Se reutiliza la fila si el archivo no cambió: conserva su miniatura.
                var item = cache.TryGetValue(e.Path, out var old) && old.Entry == e ? old : new FileItem(e, ctx);
                next[e.Path] = item;
                if ((hidden || !e.IsHidden) && query.Matches(e)) list.Add(item);
            }
            list.Sort(Comparer(key, desc));
            return (list, next);
        });
        if (source != entries || ctx != context) return; // llegó otra carpeta mientras se ordenaba
        itemsByPath = result.next;
        List.ItemsSource = result.list;
        if (selected.Count > 0)
        {
            foreach (var i in result.list) if (selected.Contains(i.Path)) List.SelectedItems.Add(i);
            if (select is not null && List.SelectedItem is not null) List.ScrollIntoView(List.SelectedItem);
        }
        if (!recreate) Scroller?.ScrollToVerticalOffset(scroll);
        if (result.list.Count > 0) Empty.Visibility = Visibility.Collapsed;
        else if (entries.Count > 0 && SearchBox.Text.Length > 0) ShowEmpty("\uE721", "Nada coincide aquí. Pulsa Intro para buscar también en las subcarpetas.");
        else ShowEmpty(IsBin ? "\uE74D" : "\uE8B7", IsBin ? "La papelera está vacía." : "Esta carpeta está vacía. Arrastra archivos aquí o pulsa Ctrl+Mayús+N para crear una carpeta.");
        UpdateStatus(); _ = MeasureAsync();
    }

    // ---------- Lo que se recuerda y lo que se calcula de cada carpeta ----------

    void Recall()
    {
        var files = App.Settings.Files; if (!files.RememberLooks) return; var look = files.LookOf(Location); View = look?.View ?? files.View;
        // En Descargas y en la papelera se busca lo último que ha entrado.
        (sortKey, descending) = look is not null ? (look.Sort, look.Descending) : IsBin || Location.Equals(KnownFolders.Downloads, StringComparison.OrdinalIgnoreCase) ? (SortKey.Date, true) : (SortKey.Name, false);
    }
    void Remember() { if (IsRealFolder && !searching) App.Settings.Files.Remember(new() { Path = Location, View = View, Sort = sortKey, Descending = descending }); App.SaveSettings(); }

    string free = "";
    async Task FreeAsync()
    {
        var where = Location; if (!IsRealFolder || Path.GetPathRoot(where) is not { Length: 3 } root) { free = ""; return; }
        var now = await Task.Run(() => { try { return $"   ·   {Format.Size(new DriveInfo(root).AvailableFreeSpace)} libres"; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; } });
        if (where == Location && now != free) { free = now; UpdateStatus(); }
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, DateTime), (long Bytes, long Until)> sizes = new();
    CancellationTokenSource measuring = new();
    /// <summary>Tamaño de las carpetas, de una en una y sin estorbar; se deja a medias al irse a otro sitio.</summary>
    async Task MeasureAsync()
    {
        measuring.Cancel(); if (!App.Settings.Files.FolderSizes || !IsRealFolder || searching || View is not (FileView.Details or FileView.Compact) || NetPath.Slow(Location)) return;
        var ct = (measuring = new()).Token; bool any = false;
        try
        {
            foreach (var i in Visible.Where(i => i.IsFolder && !i.Measured && (i.Entry.Attributes & FileAttributes.ReparsePoint) == 0))
            {
                var id = (i.Path, i.Entry.Modified);
                if (!sizes.TryGetValue(id, out var s) || Environment.TickCount64 > s.Until) { s = (await Task.Run(() => Nova.Core.Tools.SpaceAnalyzer.Total(i.Path, ct), ct), Environment.TickCount64 + 300_000); if (sizes.Count > 5000) sizes.Clear(); sizes[id] = s; }
                if (ct.IsCancellationRequested) return; i.Measure(s.Bytes); any = true;
            }
            if (any && sortKey == SortKey.Size) await RebuildAsync(); else if (any) UpdateStatus();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("Tamaño de carpetas: " + ex.Message); }
    }

    static Comparison<FileItem> Comparer(SortKey key, bool desc) => (a, b) =>
    {
        if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1; // carpetas siempre primero
        int c = key switch
        {
            SortKey.Date => a.Entry.Modified.CompareTo(b.Entry.Modified), SortKey.Size => a.Bytes.CompareTo(b.Bytes), SortKey.Packed => a.Entry.PackedSize.CompareTo(b.Entry.PackedSize),
            SortKey.Kind => string.CompareOrdinal(a.Entry.Extension, b.Entry.Extension), SortKey.Folder => NaturalComparer.Instance.Compare(a.Folder, b.Folder),
            SortKey.Ratio => (a.Entry.PackedSize / Math.Max(1.0, a.Entry.Size)).CompareTo(b.Entry.PackedSize / Math.Max(1.0, b.Entry.Size)), _ => 0,
        };
        if (c == 0) c = NaturalComparer.Instance.Compare(a.FullName, b.FullName);
        return desc ? -c : c;
    };

    public void SortBy(SortKey key)
    {
        // Para fechas y tamaños interesa ver primero lo más nuevo o lo más grande.
        descending = key == sortKey ? !descending : key is SortKey.Date or SortKey.Size or SortKey.Packed;
        sortKey = key; Remember();
        ApplyView();
        _ = RebuildAsync();
    }

    void ShowEmpty(string glyph, string text) { EmptyGlyph.Text = glyph; EmptyText.Text = text; Empty.Visibility = Visibility.Visible; }

    public ContextMenu SortMenu()
    {
        MenuItem I(string t, SortKey k) => Make.Item(t + (sortKey == k ? descending ? "  ↓" : "  ↑" : ""), () => SortBy(k), check: sortKey == k);
        return Make.Menu(I("Nombre", SortKey.Name), I(IsBin ? "Eliminado" : "Fecha", SortKey.Date), I("Tipo", SortKey.Kind), I("Tamaño", SortKey.Size));
    }

    public void SetView(FileView v)
    {
        View = App.Settings.Files.View = v; Remember();
        ApplyView();
        _ = RebuildAsync(recreate: true);
    }

    void ApplyView()
    {
        bool rows = View is FileView.Details or FileView.Compact;
        List.ItemContainerStyle = (Style)Application.Current.Resources[View switch { FileView.Details => "RowItem", FileView.Compact => "CompactItem", _ => "TileItem" }];
        List.ItemsPanel = (ItemsPanelTemplate)Resources[View switch { FileView.Icons => "IconsPanel", FileView.Gallery => "GalleryPanel", _ => "RowsPanel" }];
        List.ItemTemplate = rows ? null : (DataTemplate)Resources["Tile"];
        if (!rows) { List.View = null; return; }
        var g = new GridView { AllowsColumnReorder = false };
        void Col(string title, SortKey key, string cell, double width) => g.Columns.Add(new()
        {
            Header = new GridViewColumnHeader { Content = title + (sortKey == key ? descending ? "  ↓" : "  ↑" : ""), Tag = key, HorizontalContentAlignment = HorizontalAlignment.Left },
            CellTemplate = (DataTemplate)Resources[cell], Width = width,
        });
        Col("Nombre", SortKey.Name, "NameCell", 300);
        if (searching) Col("Ubicación", SortKey.Folder, "FolderCell", 280);
        Col(IsBin ? "Eliminado" : "Fecha", SortKey.Date, "DateCell", 135);
        if (!searching) Col("Tipo", SortKey.Kind, "KindCell", 130);
        Col("Tamaño", SortKey.Size, "SizeCell", 90);
        if (ArchiveFile is not null) { Col("Comprimido", SortKey.Packed, "PackedCell", 100); Col("Ahorro", SortKey.Ratio, "RatioCell", 75); }
        List.View = g;
        FitColumns();
    }

    void FitColumns()
    {
        if (List.View is not GridView g || List.ActualWidth < 100) return;
        g.Columns[0].Width = Math.Max(160, List.ActualWidth - 24 - g.Columns.Skip(1).Sum(c => c.Width));
    }

    ScrollViewer? Scroller => FindChild<ScrollViewer>(List);
    static T? FindChild<T>(DependencyObject root, string? name = null) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t && (name is null || t.Name == name)) return t;
            if (FindChild<T>(c, name) is { } deep) return deep;
        }
        return null;
    }

    void FocusItem(int index)
    {
        List.SelectedIndex = index;
        List.ScrollIntoView(List.Items[index]);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromIndex(index) as ListViewItem)?.Focus();
    }
    public void FocusList() { if (List.SelectedIndex >= 0) FocusItem(List.SelectedIndex); else List.Focus(); }
    public void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }

    public List<FileItem> Selected => [.. List.SelectedItems.Cast<FileItem>()];
    public List<FileItem> Visible => List.ItemsSource is IEnumerable<FileItem> i ? [.. i] : [];
    public void Select(FileItem item) { List.SelectedItem = item; List.ScrollIntoView(item); }
    public void SelectAll() => List.SelectAll();
    public void InvertSelection() { var now = List.SelectedItems.Cast<FileItem>().ToHashSet(); List.UnselectAll(); foreach (FileItem i in List.Items) if (!now.Contains(i)) List.SelectedItems.Add(i); }

    void UpdateStatus()
    {
        int total = List.Items.Count, n = List.SelectedItems.Count;
        var text = total == 1 ? "1 elemento" : $"{total:N0} elementos";
        if (n > 0) { long size = List.SelectedItems.Cast<FileItem>().Sum(i => Math.Max(0, i.Bytes)); text += $"   ·   {n:N0} seleccionado{(n == 1 ? "" : "s")}{(size > 0 ? $" ({Format.Size(size)})" : "")}"; }
        Status.Text = text + free;
        StatusActions.Children.Clear();
        if (IsBin && total > 0) StatusActions.Children.Add(Make.Button("Vaciar papelera", async () => { await RecycleBin.EmptyAsync(); await ReloadAsync(); }, ""));
        if (ArchiveFile is not null) StatusActions.Children.Add(Make.Button("Extraer todo…", () => _ = ExtractAsync(all: true), "", "\uE8B7"));
    }

    // ---------- Búsqueda en subcarpetas ----------

    async Task SearchAsync()
    {
        var text = SearchBox.Text.Trim();
        if (text.Length == 0 || ArchiveFile is not null || IsBin) return;
        SearchQuery query;
        try { query = SearchQuery.Parse(text); } catch (FormatException ex) { Status.Text = ex.Message; return; }
        filterTimer.Stop();
        loading.Cancel();
        var cts = loading = new CancellationTokenSource();
        searching = true;
        var recents = App.Settings.Files.Searches; recents.Remove(text); recents.Insert(0, text); if (recents.Count > 20) recents.RemoveAt(20);
        ApplyView();
        context.Alive = false;
        var ctx = context = new() { ShowExtensions = App.Settings.Files.ShowExtensions, Thumbnails = View is FileView.Icons or FileView.Gallery, Pixels = View == FileView.Gallery ? 256 : 48 };
        var found = new ConcurrentQueue<FileEntry>();
        var shown = new ObservableCollection<FileItem>();
        List.Visibility = Visibility.Visible; Home.Visibility = Empty.Visibility = Visibility.Collapsed;
        List.ItemsSource = shown;
        Busy.Visibility = Visibility.Visible;
        const int Max = 20000;
        void Flush() { for (int i = 0; i < 400 && shown.Count < Max && found.TryDequeue(out var e); i++) shown.Add(new(e, ctx)); if (shown.Count >= Max) cts.Cancel(); }
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Flush(), Dispatcher);
        var roots = IsHome ? DriveInfo.GetDrives().Where(d => d is { IsReady: true, DriveType: DriveType.Fixed }).Select(d => d.RootDirectory.FullName).ToList() : [Location];
        try { await FileSearch.RunAsync(roots, query, App.Settings.Files.ShowHidden, found.Enqueue, cts.Token); }
        catch (OperationCanceledException) { }
        timer.Stop();
        if (loading != cts || !searching) return;
        while (!found.IsEmpty && shown.Count < Max) Flush();
        entries = [.. shown.Select(i => i.Entry)];
        Busy.Visibility = Visibility.Hidden;
        if (shown.Count == 0) ShowEmpty("\uE721", $"No hay resultados para «{text}».");
        UpdateStatus();
        if (shown.Count >= Max) Status.Text += "   ·   hay más: afina la búsqueda";
    }

    // ---------- Barra de direcciones ----------

    void BuildCrumbs()
    {
        Crumbs.Children.Clear();
        void Add(string text, string target, string? glyph = null)
        {
            if (Crumbs.Children.Count > 0) { var sep = Make.Glyph("\uE76C", 9, "Dim"); sep.Margin = new(1, 0, 1, 0); Crumbs.Children.Add(sep); }
            var b = glyph is null ? Make.Button(text, () => Navigate(target), "") : Make.Icon(glyph, text, () => Navigate(target), 14);
            b.Padding = new(7, 4, 7, 4);
            AcceptDrop(b, () => target.StartsWith("nova:") ? null : target);
            Crumbs.Children.Add(b);
        }
        Add("Inicio", HomePath, "\uE80F");
        if (IsBin) Add("Papelera", BinPath);
        else if (!IsHome)
        {
            var parts = new Stack<string>();
            for (var p = Location; !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p)) parts.Push(p);
            int skipped = parts.Count > 5 ? parts.Count - 4 : 0, n0 = 0; // sobran niveles: unidad, «…» y los cuatro últimos
            foreach (var p in parts) if (++n0 == 2 && skipped > 1) Add("…", parts.ElementAt(skipped - 1)); else if (n0 == 1 || n0 > skipped) Add(Path.GetFileName(p) is { Length: > 0 } n ? n : p.TrimEnd('\\'), p);
        }
        CrumbHost.Visibility = Visibility.Visible;
        AddressBox.Visibility = Visibility.Collapsed;
        FitAddress();
    }

    /// <summary>En un panel estrecho cede sitio la búsqueda y, si la ruta aun así no cabe, se ve su final.</summary>
    void FitAddress()
    {
        SearchBox.Width = ActualWidth is > 0 and < 560 ? 110 : 230;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Crumbs.HorizontalAlignment = Crumbs.Children.Cast<UIElement>().Sum(c => c.DesiredSize.Width) > CrumbHost.ActualWidth - 8 ? HorizontalAlignment.Right : HorizontalAlignment.Left);
    }

    public void EditAddress()
    {
        AddressBox.Visibility = Visibility.Visible; CrumbHost.Visibility = Visibility.Hidden;
        AddressBox.Text = Location.StartsWith("nova:") ? "" : Location;
        AddressBox.Focus(); AddressBox.SelectAll();
    }
    void EndAddress() { Suggest.IsOpen = false; AddressBox.Visibility = Visibility.Collapsed; CrumbHost.Visibility = Visibility.Visible; }

    async Task SuggestAsync()
    {
        if (!AddressBox.IsKeyboardFocused) return;
        var text = AddressBox.Text;
        var options = await Task.Run(() =>
        {
            try
            {
                int slash = text.LastIndexOf('\\');
                if (slash < 2) return [];
                var dir = text[..(slash + 1)]; var start = text[(slash + 1)..];
                return Directory.EnumerateDirectories(dir, start + "*").Take(12).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return Array.Empty<string>(); }
        });
        if (AddressBox.Text != text || !AddressBox.IsKeyboardFocused) return;
        SuggestList.ItemsSource = options;
        Suggest.IsOpen = options.Length > 0;
    }

    void AddressKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: EndAddress(); List.Focus(); break;
            case Key.Down when Suggest.IsOpen: SuggestList.SelectedIndex = Math.Min(SuggestList.SelectedIndex + 1, SuggestList.Items.Count - 1); break;
            case Key.Up when Suggest.IsOpen: SuggestList.SelectedIndex = Math.Max(SuggestList.SelectedIndex - 1, -1); break;
            case Key.Tab when Suggest.IsOpen: AddressBox.Text = (SuggestList.SelectedItem ?? SuggestList.Items[0]) + "\\"; AddressBox.CaretIndex = AddressBox.Text.Length; break;
            case Key.Enter:
                var target = Suggest.IsOpen && SuggestList.SelectedItem is string s ? s : AddressBox.Text;
                EndAddress(); List.Focus();
                if (target.Trim().Length > 0) Navigate(target);
                break;
            default: return;
        }
        e.Handled = true;
    }
}

/// <summary>Índices de comprimidos ya leídos y contraseñas de esta sesión (solo en memoria).</summary>
static class ArchiveSession
{
    static readonly Dictionary<string, (DateTime Stamp, List<ArchiveItem> Items)> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> Passwords = new(StringComparer.OrdinalIgnoreCase);
    public static string? Password(string archive) => Passwords.GetValueOrDefault(archive);

    /// <returns>null si el usuario cancela la contraseña.</returns>
    public static async Task<List<ArchiveItem>?> ItemsAsync(Window? owner, string archive, CancellationToken ct)
    {
        var stamp = File.GetLastWriteTimeUtc(archive);
        if (Cache.TryGetValue(archive, out var hit) && hit.Stamp == stamp) return hit.Items;
        while (true)
        {
            try
            {
                var password = Password(archive);
                var items = await Task.Run(() => ArchiveService.List(archive, password, ct), ct);
                if (Cache.Count > 8) Cache.Clear();
                Cache[archive] = (stamp, items);
                return items;
            }
            catch (PasswordRequiredException) { if (!AskPassword(owner, archive)) return null; }
        }
    }

    public static bool AskPassword(Window? owner, string archive)
    {
        if (Dialogs.Prompt(owner, "Contraseña", $"«{Path.GetFileName(archive)}» está protegido. Escribe su contraseña:", ok: "Abrir", password: true) is not { } p) return false;
        Passwords[archive] = p;
        return true;
    }
    public static void Forget(string archive) => Passwords.Remove(archive);
}
