using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nova.App.Quick;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Arrange;

/// <summary>Las ventanas abiertas en un mapa de los monitores, los diseños para repartirlas y los perfiles guardados.</summary>
public sealed class WindowsWindow : NovaWindow
{
    static WindowSettings S => App.Settings.Windows;
    readonly Canvas map = new() { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center }; readonly TextBlock status = Make.Text("", 12.5, dim: true);
    readonly WrapPanel layouts = new() { Margin = new(-6, 0, -6, 0) }; readonly StackPanel profiles = new();
    string screen = "", drawn = "";

    protected override string DockId => "nova:windows";
    public WindowsWindow() : base("NOVA Ventanas", 1000, 780)
    {
        Icon = App.IconImage; MinWidth = 640; MinHeight = 460;
        var undo = Make.Button("Deshacer", async () => { await WindowManager.UndoAsync(); status.Text = "Las ventanas han vuelto a donde estaban."; }, "", "\uE7A7");
        var top = Make.Sides(status, Make.Row(4, undo, Make.Button("Opciones", () => App.ShowSettings("Ventanas"), "", "\uE713")));
        var body = new StackPanel { Margin = new(24, 0, 24, 24) }; body.Children.Add(top); body.Children.Add(new Border { Child = map, Padding = new(0, 10, 0, 6) });
        body.Children.Add(Head("Diseños", "Pulsa uno para repartir las ventanas del monitor marcado.", Make.Button("Diseño nuevo", () => Edit(null), "Soft", "\uE710"))); body.Children.Add(layouts);
        body.Children.Add(Head("Perfiles", "Guardan qué aplicaciones tienes abiertas y dónde, para volver a ellas con un clic.", Make.Button("Guardar lo que hay ahora", SaveProfile, "Soft", "\uE74E"))); body.Children.Add(profiles);
        Content = Make.Scroll(body); Hint();
        DrawLayouts(); DrawProfiles();
        var clock = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) => { if (WindowState != WindowState.Minimized) DrawMap(); }, Dispatcher); Closed += (_, _) => clock.Stop();
        SizeChanged += (_, _) => { drawn = ""; DrawMap(); };
    }

    void Hint() => status.Text = (S.Hotkey.Length > 0 ? $"{S.Hotkey}: colocar la ventana en uso" : "") + (S.DragZones ? (S.Hotkey.Length > 0 ? "   ·   " : "") + "Mayús al arrastrar una ventana: enseña las zonas" : "");

    static FrameworkElement Head(string title, string about, UIElement action)
    { var h = Make.Sides(Make.Column(2, Make.Text(title, 17, bold: true), Make.Text(about, 12.5, dim: true, wrap: true)), action); h.Margin = new(0, 20, 0, 12); return h; }

    // ---------- Mapa ----------

    void DrawMap()
    {
        var all = Displays.All; if (all.All(d => d.Key != screen)) screen = ""; double room = ActualWidth - 70; if (room < 100) return;
        var windows = WindowManager.Visible().Select(h => (Window: h, Bounds: WindowManager.Bounds(h), App: WindowTracker.Identify(h))).Where(w => w.App is { } a && a.Launch != "nova:windows").ToList();
        var now = $"{room:0}|{screen}|{string.Join(";", all)}|{string.Join(";", windows.Select(w => $"{w.Window}{w.Bounds}"))}|{string.Join(";", S.Active)}"; if (now == drawn || map.IsMouseCaptureWithin) return;
        drawn = now; map.Children.Clear(); int left = all.Min(d => d.Bounds.Left), top = all.Min(d => d.Bounds.Top), right = all.Max(d => d.Bounds.Right), bottom = all.Max(d => d.Bounds.Bottom);
        double k = Math.Min(room / (right - left), 270.0 / (bottom - top)); map.Width = (right - left) * k; map.Height = (bottom - top) * k + 30;
        void Put(FrameworkElement e, System.Drawing.Rectangle r, double inset) { e.Width = Math.Max(1, r.Width * k - inset * 2); e.Height = Math.Max(1, r.Height * k - inset * 2); Canvas.SetLeft(e, (r.Left - left) * k + inset); Canvas.SetTop(e, (r.Top - top) * k + inset); map.Children.Add(e); }
        for (int i = 0; i < all.Count; i++)
        {
            var d = all[i]; var name = $"Monitor {i + 1}{(d.Primary ? " (principal)" : "")}";
            var plate = Make.Button(d.Key == screen ? name + ", elegido" : name, () => { screen = d.Key; drawn = ""; DrawMap(); DrawLayouts(); }, "Soft"); plate.Content = null; plate.BorderThickness = new(d.Key == screen ? 2 : 1); plate.Res(BorderBrushProperty, d.Key == screen ? "Accent" : "Line"); Put(plate, d.Bounds, 3);
            var label = Make.Text($"{name}   ·   {S.For(d.Key).Name}", 12, dim: d.Key != screen); label.Width = d.Bounds.Width * k; label.TextAlignment = TextAlignment.Center; Canvas.SetLeft(label, (d.Bounds.Left - left) * k); Canvas.SetTop(label, (d.Bounds.Bottom - top) * k + 6); map.Children.Add(label);
        }
        foreach (var w in Enumerable.Reverse(windows))
        {
            var d = all.FirstOrDefault(d => d.Bounds.IntersectsWith(w.Bounds)); if (d is null) continue; var seen = System.Drawing.Rectangle.Intersect(w.Bounds, d.Bounds);
            var title = Native.Title(w.Window); double size = Math.Clamp(Math.Min(seen.Width, seen.Height) * k * 0.34, 14, 34); var icon = new Image { Width = size, Height = size }; if (Modules.Find(w.App!.Value.Launch) is { } m) icon.Source = m.Tile; else _ = StartHome.Load(icon, w.App.Value.Launch, 64);
            var tile = Make.Button(title, () => WindowTracker.Focus(w.Window)); tile.Content = icon; tile.ToolTip = title; tile.Padding = default; tile.BorderThickness = new(1); tile.Res(BackgroundProperty, "Hover"); tile.Res(BorderBrushProperty, "Dim");
            tile.ContextMenu = Make.Menu([Make.Item("Ir a la ventana", () => WindowTracker.Focus(w.Window), "\uE8A7"), .. all.Count > 1 ? all.Select((o, i) => (o, i)).Where(o => o.o.Device != d.Device).Select(o => Make.Item($"Llevar al monitor {o.i + 1}", () => _ = WindowManager.SendAsync(w.Window, o.o), "\uE7F4")) : [], new Separator(), Make.Item("Cerrar", () => Native.PostMessage(w.Window, 0x10, 0, 0), "\uE711")]);
            Put(tile, seen, 5);
        }
    }

    // ---------- Diseños ----------

    void DrawLayouts()
    {
        layouts.Children.Clear(); var d = Displays.Find(screen) ?? Displays.Primary; var now = S.For(d.Key); double width = 148, height = Math.Min(170, width * d.Bounds.Height / d.Bounds.Width); if (height == 170) width = 170.0 * d.Bounds.Width / d.Bounds.Height;
        foreach (var l in S.All)
        {
            var b = Make.Button(l == now ? l.Name + ", en uso" : l.Name, () => _ = Use(d, l), ""); b.Margin = new(4); b.Padding = new(8); b.Content = Make.Column(6, LayoutArt.Draw(l, width, height), Make.Text(l.Name, 12.5, bold: l == now));
            if (l == now) { b.BorderThickness = new(1.5); b.Res(BorderBrushProperty, "Accent"); }
            bool own = S.Layouts.Contains(l);
            b.ContextMenu = Make.Menu(Make.Item("Repartir las ventanas", () => _ = Use(d, l), "\uE8A7"), Make.Item("Usar en este monitor sin mover nada", () => { S.Active[d.Key] = l.Name; App.SaveSettings(); DrawLayouts(); }, "\uE73E"), Make.Item(own ? "Editar…" : "Hacer uno propio a partir de este…", () => Edit(l), "\uE70F"), new Separator(),
                own ? Make.Item("Eliminar", () => { if (!Dialogs.Confirm(this, "Eliminar diseño", $"Se eliminará «{l.Name}». Las ventanas no se mueven.", "Eliminar")) return; S.Layouts.Remove(l); App.SaveSettings(); DrawLayouts(); }, "\uE74D") : null);
            layouts.Children.Add(b);
        }
    }

    async Task Use(Display d, WindowLayout l)
    {
        var (done, refused) = await WindowManager.ArrangeAsync(d, l); DrawLayouts();
        status.Text = (done switch { 0 => "No hay ventanas que repartir en ese monitor.", 1 => "1 ventana colocada.", _ => $"{done} ventanas colocadas." }) + (refused > 0 ? $" {refused} con más permisos que NOVA se han quedado donde estaban." : "");
    }

    void Edit(WindowLayout? from) { if (new LayoutEditor(this, from).ShowDialog() == true) DrawLayouts(); }

    // ---------- Perfiles ----------

    void SaveProfile()
    {
        if (Dialogs.Prompt(this, "Guardar perfil", "Ponle un nombre:", App.Settings.ActiveWorkspace)?.Trim() is not { Length: > 0 } name) return;
        if (S.Profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } same) { if (!Dialogs.Confirm(this, "Ese perfil ya existe", $"¿Cambiar «{same.Name}» por las ventanas que hay ahora?", "Cambiar")) return; same.Windows = WindowManager.Capture(); }
        else S.Profiles.Add(new() { Name = name, Windows = WindowManager.Capture() });
        App.SaveSettings(); DrawProfiles();
    }

    void DrawProfiles()
    {
        profiles.Children.Clear();
        if (S.Profiles.Count == 0) { profiles.Children.Add(Make.Card(Make.Text("Aún no hay ninguno. Coloca tus ventanas como te gusten para trabajar o jugar y guárdalas aquí.", 13, dim: true, wrap: true))); return; }
        foreach (var p in S.Profiles.ToList())
        {
            var icons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 8, 0, 0) };
            foreach (var w in p.Windows.DistinctBy(w => w.Launch).Take(14)) { var i = new Image { Width = 22, Height = 22, Margin = new(0, 0, 8, 0), ToolTip = w.Name }; if (Modules.Find(w.Launch) is { } m) i.Source = m.Tile; else _ = StartHome.Load(i, w.Launch, 64); icons.Children.Add(i); }
            var missing = new CheckBox { IsChecked = p.OpenMissing, Content = "Abrir las que falten", Margin = new(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }; missing.Click += (_, _) => { p.OpenMissing = missing.IsChecked == true; App.SaveSettings(); };
            var more = Make.Icon("\uE712", $"Más opciones de {p.Name}", () => { }); more.Click += (_, _) => Make.Menu(Make.Item("Actualizar con lo que hay ahora", () => { p.Windows = WindowManager.Capture(); App.SaveSettings(); DrawProfiles(); }, "\uE72C"),
                Make.Item("Cambiar nombre…", () => { if (Dialogs.Prompt(this, "Cambiar nombre", "Nombre del perfil:", p.Name)?.Trim() is { Length: > 0 } n && S.Profiles.All(o => o == p || o.Name != n)) { foreach (var s in App.Settings.Workspaces.Where(s => s.Windows == p.Name)) s.Windows = n; p.Name = n; App.SaveSettings(); DrawProfiles(); } }, "\uE8AC"), new Separator(),
                Make.Item("Eliminar", () => { if (!Dialogs.Confirm(this, "Eliminar perfil", $"Se eliminará «{p.Name}». Las ventanas se quedan como están.", "Eliminar")) return; S.Profiles.Remove(p); App.SaveSettings(); DrawProfiles(); }, "\uE74D")).OpenBelow(more);
            var card = Make.Card(Make.Sides(Make.Column(0, Make.Row(10, Make.Text(p.Name, 15, bold: true), Make.Text(p.Windows.Count == 1 ? "1 ventana" : $"{p.Windows.Count} ventanas", 12, dim: true)), icons), Make.Row(4, missing, Make.Button("Aplicar", async () => { int n = await WindowManager.Apply(p); status.Text = n == 0 ? $"«{p.Name}» colocado." : p.OpenMissing ? $"«{p.Name}»: abriendo {n} que faltaban; se colocarán al aparecer." : $"«{p.Name}» colocado; {n} no estaban abiertas."; }, "Primary"), more)));
            card.Margin = new(0, 0, 0, 10); profiles.Children.Add(card);
        }
    }
}

/// <summary>Editor de diseños: se parten zonas, se quitan y se arrastran las líneas.</summary>
sealed class LayoutEditor : NovaWindow
{
    protected override string DockId => "nova:windows";
    readonly WindowLayout layout; readonly Canvas board = new(); double W, H;

    public LayoutEditor(Window owner, WindowLayout? from) : base("Editar diseño", 900, 680, owner)
    {
        var s = App.Settings.Windows; bool own = from is not null && s.Layouts.Contains(from); ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.Height;
        layout = new() { Name = own ? from!.Name : "", Zones = [.. (from ?? new() { Zones = [new(0, 0, 1, 1)] }).Zones] };
        var d = Displays.Primary; W = 840; H = W * d.Bounds.Height / d.Bounds.Width; if (H > 480) { H = 480; W = H * d.Bounds.Width / d.Bounds.Height; }
        board.Width = W; board.Height = H; board.HorizontalAlignment = HorizontalAlignment.Center;
        var name = new TextBox { Text = layout.Name, Tag = "Nombre del diseño", Width = 260 }; AutomationProperties.SetName(name, "Nombre del diseño"); var error = Make.Text("", 12.5); error.Foreground = Brushes.IndianRed;
        var save = Make.Button("Guardar", () =>
        {
            layout.Name = name.Text.Trim(); if (layout.Name.Length == 0) { error.Text = "Ponle un nombre."; name.Focus(); return; }
            if (s.All.Any(l => (!own || l != from) && l.Name.Equals(layout.Name, StringComparison.OrdinalIgnoreCase))) { error.Text = "Ya hay otro con ese nombre."; name.Focus(); return; }
            if (own) { foreach (var k in s.Active.Where(a => a.Value == from!.Name).Select(a => a.Key).ToList()) s.Active[k] = layout.Name; s.Layouts[s.Layouts.IndexOf(from!)] = layout; } else s.Layouts.Add(layout);
            App.SaveSettings(); DialogResult = true;
        }, "Primary"); save.IsDefault = true;
        var foot = Make.Sides(Make.Row(12, name, error), Make.Row(8, Make.Button("Cancelar", Close), save)); foot.Margin = new(0, 16, 0, 0);
        var about = Make.Text("Los botones de cada zona la parten en dos o la quitan. Arrastra las líneas para cambiar el tamaño; se pegan a los tercios, cuartos y mitades.", 12.5, dim: true, wrap: true); about.Margin = new(0, 0, 0, 14);
        Content = new StackPanel { Margin = new(24, 0, 24, 20), Children = { about, board, foot } }; Draw(); Loaded += (_, _) => { if (name.Text.Length == 0) name.Focus(); };
    }

    void Draw()
    {
        board.Children.Clear();
        for (int i = 0; i < layout.Zones.Count; i++)
        {
            int n = i; var r = layout.Zones[i].In(new(0, 0, (int)W, (int)H), 6);
            Button Do(string glyph, string text, Func<bool> run) { var b = Make.Icon(glyph, $"{text} la zona {n + 1}", () => { if (run()) Draw(); }, 14); b.Padding = new(6); return b; }
            var tools = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Children = { Do("\uE784", "Partir en dos columnas", () => layout.Split(n, true)), Do("\uE76F", "Partir en dos filas", () => layout.Split(n, false)) } }; if (layout.Zones.Count > 1) tools.Children.Add(Do("\uE74D", "Quitar", () => layout.Remove(n)));
            var number = Make.Text($"{i + 1}", 22, bold: true); number.HorizontalAlignment = HorizontalAlignment.Center; var middle = Make.Column(2, number, tools); middle.VerticalAlignment = VerticalAlignment.Center;
            var box = new Border { Width = r.Width, Height = r.Height, Child = middle, ClipToBounds = true }.Res(Border.BackgroundProperty, "Raised").Res(Border.CornerRadiusProperty, "RadiusS"); Canvas.SetLeft(box, r.Left); Canvas.SetTop(box, r.Top); board.Children.Add(box);
        }
        foreach (var (vertical, at, from, to) in layout.Lines().ToList())
        {
            double line = at, start = 0; var bar = new Border { CornerRadius = new(2), Width = vertical ? 4 : double.NaN, Height = vertical ? double.NaN : 4, Margin = new(3) }.Res(Border.BackgroundProperty, "Accent"); var grip = new FrameworkElementFactory(typeof(Border)); grip.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var thumb = new Thumb { Cursor = vertical ? Cursors.SizeWE : Cursors.SizeNS, Width = vertical ? 14 : (to - from) * W, Height = vertical ? (to - from) * H : 14, Focusable = true, Template = new(typeof(Thumb)) { VisualTree = grip } }; AutomationProperties.SetName(thumb, vertical ? "Línea vertical" : "Línea horizontal");
            bar.Width = vertical ? 3 : Math.Min(60, thumb.Width - 12); bar.Height = vertical ? Math.Min(60, thumb.Height - 12) : 3; bar.HorizontalAlignment = HorizontalAlignment.Center; bar.VerticalAlignment = VerticalAlignment.Center; bar.IsHitTestVisible = false;
            var holder = new Grid { Children = { thumb, bar } }; Canvas.SetLeft(holder, vertical ? at * W - 5 : from * W); Canvas.SetTop(holder, vertical ? from * H : at * H - 5); board.Children.Add(holder);
            thumb.DragStarted += (_, _) => start = vertical ? Mouse.GetPosition(board).X / W - line : Mouse.GetPosition(board).Y / H - line;
            thumb.DragDelta += (_, _) => { var p = Mouse.GetPosition(board); double want = Snap((vertical ? p.X / W : p.Y / H) - start), was = line; line = layout.MoveLine(vertical, line, want); if (line != was) Preview(); };
            thumb.DragCompleted += (_, _) => Draw();
            thumb.KeyDown += (_, e) => { double step = e.Key is Key.Left or Key.Up ? -0.02 : e.Key is Key.Right or Key.Down ? 0.02 : 0; if (step == 0) return; e.Handled = true; layout.MoveLine(vertical, line, line + step); Draw(); };
            void Preview() { if (vertical) Canvas.SetLeft(holder, line * W - 5); else Canvas.SetTop(holder, line * H - 5); for (int i = 0; i < layout.Zones.Count; i++) { var r = layout.Zones[i].In(new(0, 0, (int)W, (int)H), 6); var b = (FrameworkElement)board.Children[i]; b.Width = r.Width; b.Height = r.Height; Canvas.SetLeft(b, r.Left); Canvas.SetTop(b, r.Top); } }
        }
    }

    static double Snap(double v) { foreach (var s in new[] { 0.2, 0.25, 0.3, 1 / 3.0, 0.4, 0.5, 0.6, 2 / 3.0, 0.7, 0.75, 0.8 }) if (Math.Abs(v - s) < 0.012) return s; return v; }
}
