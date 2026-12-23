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
        var layout = Make.Icon("\uE9E9", $"Organizar {group}", () => { }, 12); layout.Padding = new(5); layout.Margin = new(4, -4, -4, -4); layout.Click += (_, _) => Make.Menu([.. LayoutItems(w.Settings)]).OpenBelow(layout);
        var add = Make.Icon("\uE710", $"Añadir a {group}", () => new AppPicker(group).Show(), 12); add.Padding = new(5); add.Margin = new(4, -4, -4, -4);
        var head = Make.Sides(Make.Row(8, Make.Glyph(AppGroups.GlyphOf(group), 14, "Accent"), Make.Text(group, 12.5, bold: true)), Make.Row(4, count, layout, add)); head.Margin = new(0, 0, 0, 8);
        void Fit() { double width = scroll.ActualWidth - 12; if (width <= 40) return;
            var s = w.Settings; double each = Math.Floor(width / (s.PerRow > 0 ? s.PerRow : Math.Max(1, Math.Floor(width / (s.IconSize + (s.HideNames ? 22 : 34))))));
            tiles.ItemWidth = each; double icon = Math.Clamp(each - 12, 14, s.IconSize); // con muchas por fila, el icono encoge para caber
            foreach (var i in tiles.Children.OfType<Button>().Select(b => (Image)((StackPanel)b.Content).Children[0])) i.Width = i.Height = icon;
        }
        void Draw()
        {
            tiles.Children.Clear(); var items = Items(group); count.Text = items.Count.ToString();
            foreach (var i in Sorted(w.Settings)) tiles.Children.Add(Tile(w.Settings, i));
            scroll.Content = items.Count > 0 ? tiles : Make.Text("Arrastra aquí aplicaciones o archivos, o pulsa +", 12.5, dim: true, wrap: true); Fit();
        }
        scroll.SizeChanged += (_, _) => Fit();
        void On(string g) { if (g == group) Draw(); }
        Changed += On; w.OnClose(() => Changed -= On); Draw();
        var root = Make.Rows((Make.Auto, head), (Make.Star, scroll)); root.Background = System.Windows.Media.Brushes.Transparent; root.AllowDrop = true;
        root.DragOver += (_, e) => { e.Effects = Dragged(e.Data) is null ? DragDropEffects.None : e.AllowedEffects.HasFlag(DragDropEffects.Move) && !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Move : DragDropEffects.Link; e.Handled = true; };
        root.Drop += (_, e) => { Drop(group, e.Data, int.MaxValue); e.Handled = true; };
        return root;
    }

    static List<DockItem> Sorted(WidgetSettings s) => s.Order switch
    {
        AppOrder.Name => [.. Items(s.Group).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)], AppOrder.MostUsed => [.. Items(s.Group).OrderByDescending(i => App.Settings.Usage.GetValueOrDefault(i.Path))], _ => Items(s.Group),
    };

    /// <summary>Cómo se organiza un grupo. Cada espacio guarda lo suyo, igual que el tamaño del widget.</summary>
    public static IEnumerable<object> LayoutItems(WidgetSettings s)
    {
        MenuItem Pick(string title, bool on, Action set) => Make.Item(title, () => { set(); Save(s.Group); }, check: on);
        yield return Make.Sub("Aplicaciones por fila", "\uE80A", [Pick("Automático", s.PerRow == 0, () => s.PerRow = 0), .. Enumerable.Range(1, 10).Select(n => Pick(n.ToString(), s.PerRow == n, () => s.PerRow = n))]);
        yield return Make.Sub("Tamaño de los iconos", "\uE8B9", [.. new[] { ("Pequeños", 26.0), ("Medianos", 38), ("Grandes", 52), ("Enormes", 72) }.Select(o => Pick(o.Item1, s.IconSize == o.Item2, () => s.IconSize = o.Item2))]);
        yield return Make.Sub("Orden", "\uE8CB", Pick("A mi gusto, arrastrando", s.Order == AppOrder.Manual, () => s.Order = AppOrder.Manual), Pick("Por nombre", s.Order == AppOrder.Name, () => s.Order = AppOrder.Name), Pick("Lo más usado primero", s.Order == AppOrder.MostUsed, () => s.Order = AppOrder.MostUsed));
        yield return Pick("Mostrar los nombres", !s.HideNames, () => s.HideNames ^= true);
    }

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
        var icon = new Image { Width = s.IconSize, Height = s.IconSize, HorizontalAlignment = HorizontalAlignment.Center }; _ = StartHome.Load(icon, item.Path, s.IconSize > 48 ? 192 : 96);
        var name = Make.Text(item.Name, 11); name.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Make.Button(item.Name, () => Launch(item), ""); b.Padding = new(4, 8, 4, 6); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Content = s.HideNames ? Make.Column(0, icon) : Make.Column(6, icon, name); b.ToolTip = item.Name; b.AllowDrop = true;
        b.ContextMenu = new(); b.ContextMenuOpening += (_, e) => { e.Handled = true; Menu(group, item).IsOpen = true; };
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

    static ContextMenu Menu(string group, DockItem item)
    {
        void Remove() { Items(group).Remove(item); Save(group); }
        return Make.Menu(
            Make.Item("Abrir", () => Launch(item), "\uE8A7"), WebLinks.IsWeb(item.Path) ? Make.Item("Cambiar dirección…", () => { if (Cards.Ask(item.Path) is { } u) { item.Path = u; Save(group); } }, "\uE71B") : Make.Item("Ejecutar como administrador", () => Files.Launch.Open(item.Path, verb: "runas"), "\uE7EF"), new Separator(),
            Make.Sub("Mover a", "\uE8DE", [.. App.Settings.AppGroups.Keys.Where(g => g != group).Select(g => Make.Item(g, () => { Remove(); Add(g, item.Path, item.Name); }))]),
            Make.Item("Cambiar nombre…", () => { if (Dialogs.Prompt(null, "Cambiar nombre", "Nombre:", item.Name) is { Length: > 0 } n) { item.Name = n; Save(group); } }, "\uE8AC"),
            Make.Item("Poner suelta en el escritorio", () => Cards.Add(item.Path, item.Name), "\uE7F4"), Make.Item("Mantener en el dock", () => App.PinToDock(item.Path, item.Name), "\uE75B"), Make.Item("Quitar del grupo", Remove, "\uE711"));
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
