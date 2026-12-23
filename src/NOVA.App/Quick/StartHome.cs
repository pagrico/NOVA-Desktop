using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Quick;

namespace Nova.App.Quick;

/// <summary>Portada del menú de NOVA: fijadas, recientes, todas las aplicaciones, carpetas, espacios y energía.</summary>
sealed class StartHome : DockPanel
{
    readonly Action hide;
    readonly ContentControl body = new() { Focusable = false };
    readonly StackPanel footer = new() { Orientation = Orientation.Horizontal };
    IReadOnlyList<IndexedApp>? listed; UIElement? all;

    public StartHome(Action hide)
    {
        this.hide = hide; Margin = new(14, 0, 14, 12);
        var power = Make.Icon("\uE7E8", "Apagar, reiniciar…", () => { }, 16); power.Click += (_, _) => { var m = Power.Menu(); m.PlacementTarget = power; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Top; m.IsOpen = true; };
        var bar = Make.Sides(footer, Make.Row(2, Do("\uE9E9", "Centro de control (Windows+A)", App.ToggleCenter), Do("\uE713", "Ajustes de NOVA", () => App.ShowSettings()), power)); bar.Margin = new(4, 8, 4, 0);
        SetDock(bar, Dock.Bottom); Children.Add(bar); Children.Add(body);
        KeyboardNavigation.SetDirectionalNavigation(body, KeyboardNavigationMode.Contained);
    }

    Button Do(string glyph, string name, Action run) => Make.Icon(glyph, name, () => { hide(); run(); }, 16);
    void Open(string path) { hide(); App.Settings.Usage[path] = App.Settings.Usage.GetValueOrDefault(path) + 1; App.SaveSettings(); Run(path); }
    static void Run(string path) { if (Directory.Exists(path)) App.OpenFiles(path); else Launch.Open(path); }
    public void FocusFirst() => body.MoveFocus(new(FocusNavigationDirection.First));

    public void Refresh()
    {
        footer.Children.Clear();
        foreach (var (name, path, glyph) in KnownFolders.All.Where(k => Directory.Exists(k.Path)).Take(5)) footer.Children.Add(Do(glyph, name, () => App.OpenFiles(path)));
        var space = Make.Button(App.Settings.ActiveWorkspace, () => { }, "", "\uE821"); space.ToolTip = "Espacio de trabajo"; space.Margin = new(8, 0, 0, 0);
        space.Click += (_, _) => { var m = Make.Menu([.. App.Settings.Workspaces.Select(w => Make.Item(w.Name, () => { hide(); App.SwitchWorkspace(w.Name); }, check: w.Name == App.Settings.ActiveWorkspace))]); m.PlacementTarget = space; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Top; m.IsOpen = true; };
        footer.Children.Add(space);
        body.Content = Home();
    }

    // ---------- Portada ----------

    static List<DockItem> Pins()
    {
        if (App.Settings.StartPins is { } saved) return saved;
        if (Index.Apps.Count == 0) return []; // el índice aún se está leyendo; se vuelve a llamar cuando termina
        // Selección inicial: lo que más se usa, lo que ya está en el dock y las aplicaciones habituales que haya instaladas.
        string[] usual = ["google chrome", "microsoft edge", "firefox", "brave", "spotify", "discord", "steam", "whatsapp", "telegram", "visual studio code", "word", "excel", "powerpoint", "outlook", "terminal", "calculadora", "bloc de notas", "herramienta recortes", "fotos", "paint", "configuracion"];
        var pins = App.Settings.Usage.OrderByDescending(u => u.Value).Select(u => Index.Apps.FirstOrDefault(a => a.Path == u.Key))
            .Concat(usual.Select(u => Index.Apps.FirstOrDefault(a => a.Folded == u))).OfType<IndexedApp>().Select(a => new DockItem { Path = a.Path, Name = a.Name });
        App.Settings.StartPins = [.. App.Settings.Look.Dock.Items.Where(i => !i.Separator && !i.Path.StartsWith("nova:")).Select(i => new DockItem { Path = i.Path, Name = i.Name }).Concat(pins).DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Take(21)];
        App.SaveSettings();
        return App.Settings.StartPins;
    }

    static StackPanel Header(string text, UIElement? right = null)
    {
        var t = Make.Text(text, 13, bold: true); var s = new StackPanel { Margin = new(8, 10, 4, 6) };
        s.Children.Add(right is null ? t : Make.Sides(t, right)); return s;
    }

    UIElement Home()
    {
        var grid = new WrapPanel();
        foreach (var p in Pins().ToList()) grid.Children.Add(Tile(p));
        var recent = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 }; var recentTitle = Header("Recientes"); recentTitle.Visibility = Visibility.Collapsed;
        _ = Recent(recent, recentTitle);
        var list = new StackPanel { Children = { Header("Fijadas", Make.Button("Todas las aplicaciones", () => { body.Content = AllApps(); FocusFirst(); }, "Soft", "\uE71D")), grid, recentTitle, recent } };
        if (grid.Children.Count == 0) list.Children.Insert(1, new Border { Padding = new(8, 6, 8, 6), Child = Make.Text(Index.Apps.Count == 0 ? "Leyendo tus aplicaciones…" : "Fija aquí lo que más uses: clic derecho en cualquier aplicación.", 12.5, dim: true) });
        return Make.Scroll(list);
    }

    Button Tile(DockItem p)
    {
        var icon = new Image { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Center }; _ = Load(icon, p.Path, 96);
        var name = Make.Text(p.Name, 11.5); name.HorizontalAlignment = HorizontalAlignment.Center; name.MaxWidth = 78;
        var b = Make.Button(p.Name, () => Open(p.Path), ""); b.Width = 91; b.Height = 82; b.Padding = new(4); b.Content = Make.Column(8, icon, name); b.ToolTip = p.Name;
        b.ContextMenu = Menu(p.Path, p.Name, hide, () => body.Content = Home());
        Point? grab = null; b.AllowDrop = true;
        b.PreviewMouseLeftButtonDown += (_, e) => grab = e.GetPosition(this);
        b.PreviewMouseMove += (_, e) => { if (grab is { } g && e.LeftButton == MouseButtonState.Pressed && (e.GetPosition(this) - g).Length > 8) { grab = null; DragDrop.DoDragDrop(b, new DataObject("nova-pin", p), DragDropEffects.Move); } };
        b.Drop += (_, e) => { if (e.Data.GetData("nova-pin") is not DockItem moved || moved == p || App.Settings.StartPins is not { } pins) return; int to = pins.IndexOf(p); pins.Remove(moved); pins.Insert(to, moved); App.SaveSettings(); body.Content = Home(); };
        return b;
    }

    async Task Recent(Panel panel, UIElement title)
    {
        var paths = App.Settings.Files.Recent.Take(12).ToList();
        // Una unidad de red apagada tarda segundos en contestar: se comprueba fuera del hilo de la interfaz.
        foreach (var path in await Task.Run(() => paths.Where(p => File.Exists(p) || Directory.Exists(p)).Take(6).ToList()))
        {
            title.Visibility = Visibility.Visible;
            var b = Row(path, Path.GetFileName(path) is { Length: > 0 } n ? n : path, Path.GetDirectoryName(path) ?? "", () => { hide(); if (Directory.Exists(path)) App.OpenFiles(path); else { App.RememberRecent(path); Launch.Open(path); } });
            b.ContextMenu = Make.Menu(Make.Item("Mostrar en NOVA Files", () => { hide(); App.OpenFiles(path); }, "\uE8DA"), Make.Item("Quitar de recientes", () => { App.Settings.Files.Recent.Remove(path); App.SaveSettings(); body.Content = Home(); }, "\uE711"));
            panel.Children.Add(b);
        }
    }

    static Button Row(string path, string name, string? sub, Action run)
    {
        var icon = new Image { Width = 26, Height = 26, Margin = new(0, 0, 12, 0) }; _ = Load(icon, path, 64); SetDock(icon, Dock.Left);
        var text = sub is null ? (UIElement)Make.Text(name, 13) : Make.Column(1, Make.Text(name, 13), Make.Text(sub, 11, dim: true));
        var b = Make.Button(name, run, ""); b.Padding = new(8, 6, 8, 6); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Content = new DockPanel { Children = { icon, text } };
        return b;
    }

    static async Task Load(Image i, string path, int size) => i.Source = Directory.Exists(path) ? FolderArt.Image : await Icons.LoadAsync(path, size);

    // ---------- Todas las aplicaciones ----------

    UIElement AllApps()
    {
        if (listed == Index.Apps && all is not null) return all;
        listed = Index.Apps; var s = new StackPanel(); string letter = ""; System.Windows.Controls.Primitives.UniformGrid? group = null;
        foreach (var a in listed.OrderBy(a => a.Folded, StringComparer.Ordinal))
        {
            var l = char.IsLetter(a.Folded.FirstOrDefault()) ? char.ToUpperInvariant(a.Folded[0]).ToString() : "#";
            if (l != letter || group is null) { letter = l; s.Children.Add(Header(l)); s.Children.Add(group = new() { Columns = 2 }); }
            var b = Row(a.Path, a.Name, null, () => Open(a.Path)); b.ContextMenu = new(); b.ContextMenuOpening += (_, _) => b.ContextMenu = Menu(a.Path, a.Name, hide, null);
            group.Children.Add(b);
        }
        var back = Make.Button("Volver", () => { body.Content = Home(); FocusFirst(); }, "Soft", "\uE72B");
        return all = Make.Rows((Make.Auto, Header($"{listed.Count} aplicaciones", back)), (Make.Star, Make.Scroll(s)));
    }

    // ---------- Menú de cada aplicación ----------

    public static ContextMenu Menu(string path, string name, Action hide, Action? changed)
    {
        var pins = Pins(); var pin = pins.FirstOrDefault(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        void Change(Action a) { a(); App.SaveSettings(); changed?.Invoke(); }
        return Make.Menu(
            Make.Item("Abrir", () => { hide(); Run(path); }, "\uE8A7"),
            Make.Item("Ejecutar como administrador", () => { hide(); Launch.Open(path, verb: "runas"); }, "\uE7EF"), new Separator(),
            pin is null ? Make.Item("Fijar en el menú", () => Change(() => pins.Add(new() { Path = path, Name = name })), "\uE718") : Make.Item("Quitar del menú", () => Change(() => pins.Remove(pin)), "\uE77A"),
            Make.Item("Mantener en el dock", () => App.PinToDock(path, name), "\uE75B"), new Separator(),
            Make.Item("Desinstalar o cambiar…", () => { hide(); Launch.Open("ms-settings:appsfeatures"); }, "\uE74D"));
    }
}
