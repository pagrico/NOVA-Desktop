using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Nova.App.Files;
using Nova.App.Quick;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Quick;

namespace Nova.App.Desktop;

/// <summary>Grupos de aplicaciones del escritorio: Juegos, Multimedia, Trabajo o los que se creen. El contenido es el mismo en todos los espacios.</summary>
static class Groups
{
    public static event Action<string>? Changed;
    public static List<DockItem> Items(string group)
    {
        var all = App.Settings.AppGroups; if (!all.TryGetValue(group, out var list)) all[group] = list = [];
        return list;
    }

    /// <summary>Muestra el grupo en este espacio. La primera vez busca qué aplicaciones instaladas le corresponden.</summary>
    public static async Task ShowAsync(string group)
    {
        if (!App.Settings.AppGroups.ContainsKey(group))
        {
            Items(group); if (group == "Streaming") foreach (var (name, url) in WebLinks.Presets.Take(WebLinks.Popular)) Items(group).Add(new() { Path = url, Name = name });
            else if (Quick.Index.Apps.Count == 0) await Quick.Index.RefreshAsync();
            foreach (var a in Quick.Index.Apps.Where(a => AppGroups.Fits(group, a.Folded, a.Path)).DistinctBy(a => a.Folded).Take(24)) Items(group).Add(new() { Path = a.Path, Name = a.Name });
        }
        var look = App.Settings.Look; var w = look.Widgets.FirstOrDefault(w => w.Type == "apps" && w.Group == group);
        if (w is null) look.Widgets.Add(w = new() { Type = "apps", Group = group });
        w.Enabled = true; WidgetLayout.Fit(w); App.SaveSettings(); App.ApplyDesktop(); Changed?.Invoke(group);
    }
    public static bool Shown(string group) => App.Settings.Look.Widgets.Any(w => w.Type == "apps" && w.Group == group && w.Enabled);

    public static void Delete(string group)
    {
        App.Settings.AppGroups.Remove(group); App.Settings.Look.Widgets.RemoveAll(w => w.Type == "apps" && w.Group == group);
        foreach (var s in App.Settings.Workspaces) s.Look.Widgets.RemoveAll(w => w.Type == "apps" && w.Group == group);
        App.SaveSettings(); App.ApplyDesktop();
    }

    public static void Save(string group) { App.SaveSettings(); Changed?.Invoke(group); }
    public static void Add(string group, string path, string name, int at = int.MaxValue)
    {
        var list = Items(group); if (list.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
        list.Insert(Math.Min(at, list.Count), new() { Path = path, Name = name }); Save(group);
    }

    public static string? AskName()
    {
        if (Dialogs.Prompt(null, "Grupo nuevo", "Ponle un nombre:", "Mis aplicaciones")?.Trim() is not { Length: > 0 } n) return null;
        if (!App.Settings.AppGroups.ContainsKey(n)) return n;
        Dialogs.Error(null, "Ese nombre ya existe", "Elige otro nombre para el grupo."); return null;
    }

    // ---------- Widget ----------

    public static UIElement Build(WidgetWindow w)
    {
        var group = w.Settings.Group; var tiles = new WrapPanel(); var scroll = Make.Scroll(tiles); var count = Make.Text("", 12, dim: true);
        var layout = Make.Icon("\uE9E9", $"Personalizar {group}", () => CustomizeWindow.Show(w.Settings, group), 12); layout.Padding = new(5); layout.Margin = new(4, -4, -4, -4);
        var add = Make.Icon("\uE710", $"Añadir a {group}", () => new AppPicker(group).Show(), 12); add.Padding = new(5); add.Margin = new(4, -4, -4, -4);
        var find = Make.Icon("\uE721", $"Buscar en {group}", () => w.Search?.Invoke(), 12); find.Padding = new(5); find.Margin = new(4, -4, -4, -4);
        var title = Make.Row(8, Make.Glyph(AppGroups.GlyphOf(group), 14, "Accent"), Make.Text(group, 12.5, bold: true));
        var box = new TextBox { Tag = $"Buscar en {group}…", Visibility = Visibility.Collapsed, Padding = new(8, 3, 8, 3), Margin = new(-4, -5, 8, -5) }; AutomationProperties.SetName(box, $"Buscar en {group}");
        var head = Make.Sides(new Grid { Children = { title, box } }, Make.Row(4, count, find, layout, add)); head.Margin = new(0, 0, 0, 8); var before = Native.GetForegroundWindow();
        bool searching() => box.Visibility == Visibility.Visible;
        void Search(bool on)
        {
            if (on == searching()) return;
            box.Visibility = on ? Visibility.Visible : Visibility.Collapsed; title.Visibility = on ? Visibility.Collapsed : Visibility.Visible; box.Text = ""; Filter(); Fit();
            if (on) { w.TakeKeyboard(); box.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => Keyboard.Focus(box)); } else if (w.HasKeyboard) Native.SetForegroundWindow(before);
        }
        Button? Filter()
        {
            var all = tiles.Children.OfType<Button>().ToList(); foreach (var b in all) { b.Visibility = box.Text.Length == 0 || Fuzzy.HasWords((string)b.ToolTip, box.Text) ? Visibility.Visible : Visibility.Collapsed; b.ClearValue(Control.BackgroundProperty); }
            var hits = all.Where(b => b.Visibility == Visibility.Visible).ToList(); count.Text = box.Text.Length == 0 ? $"{all.Count}" : $"{hits.Count} de {all.Count}";
            if (box.Text.Length == 0 || hits.Count == 0) return null; hits[0].Res(Control.BackgroundProperty, "Hover"); return hits[0]; // la que abre Intro
        }
        void Left() { if (w.HasKeyboard) return; before = Native.GetForegroundWindow(); if (searching()) Search(false); } // la última ventana que no es este widget: a ella vuelve el teclado
        box.TextChanged += (_, _) => { Filter(); scroll.ScrollToTop(); }; App.Hub.ForegroundChanged += Left; w.OnClose(() => App.Hub.ForegroundChanged -= Left);
        head.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.OriginalSource == box && Filter() is { } first) { e.Handled = true; first.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Search(false); }
            else if (e.Key == Key.Down && e.OriginalSource == box) { e.Handled = true; (Filter() ?? tiles.Children.OfType<Button>().FirstOrDefault())?.Focus(); }
        };
        void Fit()
        {
            var s = w.Settings; find.Visibility = s.HideSearch ? Visibility.Collapsed : Visibility.Visible; head.Visibility = s.HideTitle && !searching() ? Visibility.Collapsed : Visibility.Visible;
            double width = scroll.ActualWidth - 12; if (width <= 40) return;
            var (columns, each, size) = AppGroups.Columns(width, s.PerRow, s.IconSize, s.ColumnGap, !s.HideNames); tiles.ItemWidth = each; tiles.MaxWidth = columns * each;
            double pad = Math.Min(s.RowGap / 2, 8), side = s.ColumnGap > 0 ? Math.Min(s.ColumnGap / 2, 4) : 4; // el resto de la separación va fuera del botón
            foreach (var b in tiles.Children.OfType<Button>())
            {
                var parts = ((StackPanel)b.Content).Children; var icon = (Image)parts[0]; var name = (TextBlock)parts[1]; icon.Width = icon.Height = size;
                name.FontSize = s.NameSize; name.Visibility = s.HideNames ? Visibility.Collapsed : Visibility.Visible; b.Padding = new(side, pad, side, pad); b.Margin = new(0, 0, 0, s.RowGap - pad * 2);
            }
        }
        void Draw()
        {
            tiles.Children.Clear(); var items = Items(group);
            foreach (var i in Sorted(w.Settings)) tiles.Children.Add(Tile(w.Settings, i));
            scroll.Content = items.Count > 0 ? tiles : Make.Text("Arrastra aquí aplicaciones o archivos, o pulsa +", 12.5, dim: true, wrap: true); Filter(); Fit();
        }
        scroll.SizeChanged += (_, _) => Fit(); w.Restyle = Fit; w.Search = () => Search(!searching());
        void On(string g) { if (g == group) Draw(); }
        Changed += On; w.OnClose(() => Changed -= On); Draw();
        var root = Make.Rows((Make.Auto, head), (Make.Star, scroll)); root.Background = System.Windows.Media.Brushes.Transparent; root.AllowDrop = true;
        root.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && searching()) { e.Handled = true; Search(false); } };
        root.DragOver += (_, e) => { e.Effects = Dragged(e.Data) is null ? DragDropEffects.None : e.AllowedEffects.HasFlag(DragDropEffects.Move) && !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Move : DragDropEffects.Link; e.Handled = true; };
        root.Drop += (_, e) => { Drop(group, e.Data, int.MaxValue); e.Handled = true; };
        return root;
    }

    static List<DockItem> Sorted(WidgetSettings s) => s.Order switch
    {
        AppOrder.Name => [.. Items(s.Group).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)], AppOrder.MostUsed => [.. Items(s.Group).OrderByDescending(i => App.Settings.Usage.GetValueOrDefault(i.Path))], _ => Items(s.Group),
    };

    static List<DockItem>? Dragged(IDataObject d) => d.GetData("nova-app") is (string, DockItem) ? [(((string, DockItem))d.GetData("nova-app")).Item2] : d.GetData("nova-pin") is DockItem p ? [p]
        : d.GetData(DataFormats.UnicodeText) is string text && WebLinks.IsWeb(text) && WebLinks.Normalize(text) is { } url ? [new() { Path = url, Name = WebLinks.NameOf(url) }] // arrastrada desde el navegador
        : d.GetData(DataFormats.FileDrop) is string[] files ? [.. files.Select(f => new DockItem { Path = f, Name = Path.GetFileNameWithoutExtension(f) is { Length: > 0 } n ? n : f })] : null;

    static void Drop(string group, IDataObject d, int at)
    {
        if (Dragged(d) is not { } items) return;
        if (d.GetData("nova-app") is (string from, DockItem moved)) { var old = Items(from); int was = old.IndexOf(moved); old.Remove(moved); if (from == group && was < at && at != int.MaxValue) at--; if (from != group) Save(from); }
        foreach (var i in items) { Add(group, i.Path, i.Name, at); if (at != int.MaxValue) at++; }
        Save(group);
    }

    static Button Tile(WidgetSettings s, DockItem item)
    {
        var group = s.Group;
        var icon = new Image { Width = s.IconSize, Height = s.IconSize, HorizontalAlignment = HorizontalAlignment.Center }; _ = StartHome.Load(icon, item.Path, 192);
        var name = Make.Text(item.Name, 11); name.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Make.Button(item.Name, () => Launch(item), ""); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Content = Make.Column(6, icon, name); b.ToolTip = item.Name; b.AllowDrop = true;
        b.ContextMenu = new(); b.ContextMenuOpening += (_, e) => { e.Handled = true; Menu(s, item).IsOpen = true; };
        Point? grab = null;
        b.PreviewMouseLeftButtonDown += (_, e) => grab = e.GetPosition(b);
        b.PreviewMouseMove += (_, e) => { if (grab is not { } g || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(b) - g).Length <= 8) return; grab = null; b.Opacity = 0.4; DragDrop.DoDragDrop(b, new DataObject("nova-app", (group, item)), DragDropEffects.Move); b.Opacity = 1; };
        b.Drop += (_, e) =>
        {
            if (s.Order != AppOrder.Manual) { var shown = Sorted(s); var list = Items(group); list.Clear(); list.AddRange(shown); s.Order = AppOrder.Manual; } // colocarla a mano parte del orden que se ve
            Drop(group, e.Data, Items(group).IndexOf(item)); e.Handled = true;
        };
        return b;
    }

    static void Launch(DockItem i) => Cards.Open(i.Path);

    static ContextMenu Menu(WidgetSettings s, DockItem item)
    {
        var group = s.Group;
        void Remove() { Items(group).Remove(item); Save(group); }
        return Make.Menu(
            Make.Item("Abrir", () => Launch(item), "\uE8A7"), WebLinks.IsWeb(item.Path) ? Make.Item("Cambiar dirección…", () => { if (Cards.Ask(item.Path) is { } u) { item.Path = u; Save(group); } }, "\uE71B") : Make.Item("Ejecutar como administrador", () => Files.Launch.Open(item.Path, verb: "runas"), "\uE7EF"), new Separator(),
            Make.Sub("Mover a", "\uE8DE", [.. App.Settings.AppGroups.Keys.Where(g => g != group).Select(g => Make.Item(g, () => { Remove(); Add(g, item.Path, item.Name); }))]),
            Make.Item("Cambiar nombre…", () => { if (Dialogs.Prompt(null, "Cambiar nombre", "Nombre:", item.Name) is { Length: > 0 } n) { item.Name = n; Save(group); } }, "\uE8AC"),
            Make.Item("Poner suelta en el escritorio", () => Cards.Add(item.Path, item.Name), "\uE7F4"), Make.Item("Mantener en el dock", () => App.PinToDock(item.Path, item.Name), "\uE75B"), Make.Item("Quitar del grupo", Remove, "\uE711"), new Separator(), Make.Item($"Personalizar {group}…", () => CustomizeWindow.Show(s, group), "\uE9E9"));
    }
}

/// <summary>Lista de todo lo instalado con casillas para elegir qué va en un grupo o suelto en el escritorio.</summary>
sealed class AppPicker : NovaWindow
{
    protected override string DockId => "nova:settings";
    public AppPicker(string group) : this("Aplicaciones de " + group, group, p => Groups.Items(group).Any(i => i.Path.Equals(p, StringComparison.OrdinalIgnoreCase)), (path, name) => Groups.Add(group, path, name),
        p => { Groups.Items(group).RemoveAll(i => i.Path.Equals(p, StringComparison.OrdinalIgnoreCase)); Groups.Save(group); }) { }
    /// <summary>Para las tarjetas sueltas.</summary>
    public AppPicker() : this("Aplicaciones en el escritorio", "", Cards.Shown, Cards.Add, Cards.Remove) { }

    AppPicker(string title, string group, Func<string, bool> has, Action<string, string> add, Action<string> remove) : base(title, 460, 620)
    {
        Icon = App.IconImage;
        var search = new TextBox { Tag = "Buscar una aplicación…", Margin = new(20, 4, 20, 10) }; AutomationProperties.SetName(search, "Buscar una aplicación");
        var list = new StackPanel { Margin = new(14, 0, 14, 0) }; int run = 0;
        async void Draw()
        {
            int mine = ++run; if (Quick.Index.Apps.Count == 0) { list.Children.Clear(); list.Children.Add(Make.Text("Leyendo tus aplicaciones…", 13, dim: true)); await Quick.Index.RefreshAsync(); if (mine != run) return; }
            bool In(IndexedApp a) => has(a.Path);
            var text = Fuzzy.Fold(search.Text.Trim()); list.Children.Clear();
            // Primero lo elegido, luego lo que encaja con el grupo, luego el resto.
            foreach (var a in Quick.Index.Apps.Where(a => a.Folded.Contains(text) && !a.Path.Contains(@"\http", StringComparison.OrdinalIgnoreCase)).OrderByDescending(In).ThenByDescending(a => AppGroups.Fits(group, a.Folded, a.Path)).ThenBy(a => a.Folded, StringComparer.Ordinal).ToList())
            {
                var icon = new Image { Width = 26, Height = 26, Margin = new(0, 0, 12, 0) }; bool asked = false;
                var check = new CheckBox { IsChecked = In(a), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(check, a.Name);
                check.Checked += (_, _) => add(a.Path, a.Name); check.Unchecked += (_, _) => remove(a.Path);
                var row = Make.Sides(Make.Row(0, icon, Make.Text(a.Name, 13)), check); row.Margin = new(6, 5, 6, 5); row.Background = System.Windows.Media.Brushes.Transparent; row.MouseLeftButtonUp += (_, e) => { if (!check.IsMouseOver) check.IsChecked ^= true; };
                row.Loaded += (_, _) => { if (!asked) { asked = true; _ = StartHome.Load(icon, a.Path, 64); } }; list.Children.Add(row);
            }
            if (list.Children.Count == 0) list.Children.Add(Make.Text("No hay ninguna con ese nombre", 13, dim: true));
        }
        search.TextChanged += (_, _) => Draw(); Draw();
        var file = Make.Button("Añadir archivo…", () => { var d = new Microsoft.Win32.OpenFileDialog { Title = title, Multiselect = true, DereferenceLinks = false }; if (d.ShowDialog(this) == true) foreach (var f in d.FileNames) add(f, Path.GetFileNameWithoutExtension(f)); }, "Soft", "\uE8E5");
        file.HorizontalAlignment = HorizontalAlignment.Left; var web = Make.Button("Añadir una web…", () => { if (Cards.Ask() is { } u) add(u, WebLinks.NameOf(u)); }, "Soft", "\uE774"); var foot = Make.Sides(Make.Row(8, file, web), Make.Button("Listo", Close, "Primary")); foot.Margin = new(20, 12, 20, 18);
        Content = Make.Rows((Make.Auto, search), (Make.Star, Make.Scroll(list)), (Make.Auto, foot)); Loaded += (_, _) => { Activate(); search.Focus(); };
    }
}
