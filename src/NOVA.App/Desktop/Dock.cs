using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Path = System.IO.Path;

namespace Nova.App.Desktop;

/// <summary>Dock flotante. En reposo no dibuja ni anima nada; el efecto de lupa solo corre con el ratón encima.</summary>
public sealed class DockWindow : Window
{
    sealed class Slot
    {
        public required string Path; public required string Name; public DockItem? Pinned; public RunningApp? App;
        public required Canvas Box; public required Image Picture; public required Rectangle Dot;
        public double Scale = 1, Target = 1;
    }

    static readonly List<DockWindow> docks = [];
    /// <summary>Monitor en el que va, como lo guarda <see cref="Display.Key"/>.</summary>
    readonly string key;
    static DockSettings S => App.Settings.Look.Dock;
    readonly StackPanel strip = new();
    readonly Border plate = new() { BorderThickness = new(1) };
    readonly Border label = new() { BorderThickness = new(1), CornerRadius = new(8), Padding = new(10, 5, 10, 6), Visibility = Visibility.Hidden, IsHitTestVisible = false };
    readonly TextBlock labelText = Make.Text("", 12.5);
    readonly Canvas overlay = new() { IsHitTestVisible = false };
    readonly Border trigger = new() { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
    readonly TranslateTransform slide = new();
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly List<Slot> slots = [];
    List<RunningApp> running = [];
    System.Drawing.Rectangle area, monitor, spot;
    readonly StackPanel status = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock bell = Make.Glyph("\uEA8F", 16), unread = Make.Text("", 12, bold: true).Res(TextBlock.ForegroundProperty, "Accent"); readonly StackPanel bellBox;
    readonly TextBlock clock = Make.Text("", 14, bold: true), date = Make.Text("", 11, dim: true);
    readonly DispatcherTimer hover = new() { Interval = TimeSpan.FromMilliseconds(420) };
    readonly HashSet<nint> attention = [];
    PreviewWindow? preview; Slot? hovered;
    double slideTarget; bool animating, menuOpen; int ticks; DateTime? touching; DateTime stay, atEdgeLast, checkedAt;
    bool Horizontal => S.Edge is DockEdge.Bottom or DockEdge.Top;

    // ---------- Uno por monitor ----------

    /// <summary>Crea los que faltan, quita los que sobran y los vuelve a dibujar.</summary>
    public static void Apply() { var had = docks.ToList(); Sync(); foreach (var d in had.Where(docks.Contains)) d.Rebuild(); }
    /// <summary>Tras cambiar de pantallas.</summary>
    public static void Arrange() { Sync(); foreach (var d in docks) d.Place(); }
    static void RebuildAll() { foreach (var d in docks.ToList()) d.Rebuild(); }
    /// <summary>Tras cerrar o finalizar algo los docks siguen a la vista unos segundos, para ver el resultado o cerrar otra cosa.</summary>
    public static async void StayAll()
    {
        foreach (var d in docks) d.stay = DateTime.Now.AddSeconds(5);
        await Task.Delay(400); RebuildAll(); // el icono se quita ya, aunque el ratón esté encima
    }

    public static void CloseAll() { foreach (var d in docks.ToList()) d.Close(); }
    static bool Sync()
    {
        List<string> wanted = !S.Enabled ? [] : S.AllScreens ? [.. Displays.All.Select(d => d.Key)] : [S.Screen]; bool changed = false;
        foreach (var d in docks.Where(d => !wanted.Contains(d.key)).ToList()) { d.Close(); changed = true; }
        foreach (var k in wanted.Where(k => docks.All(d => d.key != k)).ToList()) { new DockWindow(k).Show(); changed = true; }
        return changed;
    }

    /// <summary>Repaso cada pocos segundos: pase lo que pase con Windows, el dock tiene que seguir existiendo, en su sitio y por encima.</summary>
    public static void Check()
    {
        if (Sync()) Log.Info($"Dock repuesto: {docks.Count}");
        foreach (var d in docks) d.Verify();
        if (!Taskbar.Replaced) return;
        Taskbar.Hide(App.Settings.OriginalTaskbarAutoHide == true); if (!DesktopShell.TaskbarAutoHide) DesktopShell.TaskbarAutoHide = true;
    }

    bool misplaced;
    void Verify()
    {
        if (!IsLoaded || !IsVisible) return;
        var h = new WindowInteropHelper(this).Handle; Native.GetWindowRect(h, out var r); var here = Displays.Find(key) ?? Displays.Primary;
        bool wrong = new System.Drawing.Rectangle(r.Left, r.Top, r.Width, r.Height) != spot || here.Bounds != monitor || here.WorkingArea != area;
        if (wrong) { if (!misplaced) Log.Info("Dock recolocado"); Place(); }
        misplaced = wrong; if ((Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) & 8) == 0) Raise(h);
    }
    static void Raise(nint h) => Native.SetWindowPos(h, -1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    static (DateTime At, List<RunningApp> Apps) shot;
    /// <summary>Todos los docks enseñan lo mismo: una consulta sirve para todos.</summary>
    static List<RunningApp> Running(double seconds) { if ((DateTime.Now - shot.At).TotalSeconds > seconds) shot = (DateTime.Now, WindowTracker.Snapshot()); return shot.Apps; }

    DockWindow(string key)
    {
        this.key = key; docks.Add(this); Closed += (_, _) => docks.Remove(this); Native.NoUserClose(this);
        Title = "NOVA Dock"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; AllowDrop = true; WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        plate.Res(Border.BackgroundProperty, "DockGlass").Res(Border.BorderBrushProperty, "GlassLine"); plate.Child = strip; plate.RenderTransform = slide;
        label.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line"); label.Child = labelText; overlay.Children.Add(label);
        Content = new Grid { Children = { trigger, plate, overlay } };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            HwndSource.FromHwnd(h)!.AddHook((nint _, int msg, nint _, nint _, ref bool handled) => { if (msg != Native.WM_MOUSEACTIVATE) return 0; handled = true; return 3; }); // pulsar el dock no quita el foco a la ventana activa
        };
        MouseMove += (_, e) => Magnify(e);
        MouseLeave += (_, _) => { foreach (var s in slots) s.Target = 1; label.Visibility = Visibility.Hidden; Animate(); };
        plate.ContextMenu = Make.Menu(Make.Item("Añadir separador", () => { S.Items.Add(new() { Separator = true }); Changed(); }, "\uE738"), Make.Item("Ajustes del dock…", () => App.ShowSettings("Dock"), "\uE713"));
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : e.Data.GetDataPresent("nova-dock") ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        Drop += OnDrop;
        tick.Tick += (_, _) => OnTick();
        hover.Tick += (_, _) => { hover.Stop(); if (hovered is { } s) ShowPreview(s); };
        clock.HorizontalAlignment = date.HorizontalAlignment = HorizontalAlignment.Center; status.Children.Add(clock); status.Children.Add(date);
        bellBox = Make.Row(5, bell, unread); App.Hub.Flashed += OnFlash; Notices.UnreadChanged += UpdateBell;
        App.Hub.ForegroundChanged += OnTick;
        Theme.Changed += OnTheme;
        Closed += (_, _) => { tick.Stop(); hover.Stop(); preview?.Close(); App.Hub.Flashed -= OnFlash; Notices.UnreadChanged -= UpdateBell; App.Hub.ForegroundChanged -= OnTick; Theme.Changed -= OnTheme; CompositionTarget.Rendering -= Frame; };
        Loaded += (_, _) => { Rebuild(); tick.Start(); };
    }

    void OnTheme() => plate.CornerRadius = (CornerRadius)Application.Current.Resources["Radius"];
    static void Changed() { App.SaveSettings(); RebuildAll(); }

    // ---------- Construcción ----------

    public void Rebuild()
    {
        if (!IsLoaded) return;
        running = Running(0.1);
        strip.Children.Clear(); slots.Clear();
        strip.Orientation = Horizontal ? Orientation.Horizontal : Orientation.Vertical;
        hovered = null; hover.Stop();
        if (S.ShowMenu) { Add("nova:start", "Menú de NOVA", null, null); if (S.Items.Count > 0) strip.Children.Add(Separator(null)); }
        var claimed = new HashSet<RunningApp>();
        foreach (var item in S.Items)
        {
            if (item.Separator) { strip.Children.Add(Separator(item)); continue; }
            var app = running.FirstOrDefault(r => Matches(item.Path, r)); if (app is not null) claimed.Add(app);
            Add(item.Path, item.Name.Length > 0 ? item.Name : Path.GetFileNameWithoutExtension(item.Path), item, app);
        }
        if (S.ShowRunning)
        {
            var extra = running.Where(r => !claimed.Contains(r)).ToList();
            if (extra.Count > 0 && slots.Count > 0) strip.Children.Add(Separator(null));
            foreach (var r in extra) Add(r.Launch, r.Name, null, r);
        }
        if (S.ShowStatus) { strip.Children.Add(Separator(null)); if (BellShown) strip.Children.Add(BellButton()); strip.Children.Add(StatusButton()); }
        OnTheme();
        Place();
    }

    /// <summary>Reloj al final del dock: abre el centro de control y la rueda cambia el volumen.</summary>
    Button StatusButton()
    {
        (status.Parent as Button)?.Content = null; UpdateClock();
        var b = Make.Button("Centro de control", App.ToggleCenter, ""); b.Content = status; b.Padding = new(8, 4, 8, 4); b.Focusable = false; b.VerticalAlignment = VerticalAlignment.Center;
        b.MouseWheel += (_, e) => { if (Audio.Master() is not { } v) return; float now = Math.Clamp(v.GetScalar() + (e.Delta > 0 ? 0.02f : -0.02f), 0, 1); v.SetScalar(now, Guid.Empty); date.Text = $"Vol. {now * 100:0} %"; };
        b.ContextMenuOpening += (_, e) => e.Handled = true; b.ContextMenu = new();
        return b;
    }
    static bool BellShown => App.Settings.Notices is { Enabled: true, Bell: true };
    /// <summary>Campana con las notificaciones que aún no se han mirado.</summary>
    Button BellButton()
    {
        UpdateBell(); (bellBox.Parent as Button)?.Content = null;
        var b = Make.Button("Notificaciones", App.ToggleNotices, ""); b.Content = bellBox; b.Padding = new(8, 6, 8, 6); b.Focusable = false; b.VerticalAlignment = VerticalAlignment.Center; b.ContextMenu = Notices.Options(""); return b;
    }
    void UpdateBell() { unread.Text = Notices.Unread > 99 ? "99+" : $"{Notices.Unread}"; unread.Visibility = Notices.Unread == 0 ? Visibility.Collapsed : Visibility.Visible; bell.Res(TextBlock.ForegroundProperty, Notices.Unread == 0 ? "Text" : "Accent"); bellBox.ToolTip = Notices.Unread switch { 0 => "Notificaciones", 1 => "1 notificación nueva", var n => $"{n} notificaciones nuevas" }; }
    void UpdateClock()
    {
        var now = DateTime.Now; clock.Text = now.ToString("HH:mm"); clock.FontSize = Horizontal ? 14 : 12.5;
        date.Text = now.ToString("ddd d", System.Globalization.CultureInfo.CurrentUICulture);
    }

    void OnFlash(nint h) { if (h != Native.GetForegroundWindow() && attention.Add(h)) foreach (var s in slots.Where(s => s.App?.Windows.Contains(h) == true)) { Mark(s); s.Scale = 1.25; Animate(); } }
    /// <summary>El punto indica «abierta»; más largo si tiene varias ventanas, una barra si es la que se está usando, y naranja si pide atención.</summary>
    void Mark(Slot s)
    {
        bool call = s.App?.Windows.Any(attention.Contains) == true, active = s.App?.Windows.Contains(marked) == true; if (call) s.Dot.Fill = Brushes.Orange; else s.Dot.SetResourceReference(Shape.FillProperty, "Accent");
        double wide = active ? 16 : call || s.App is { Windows.Count: > 1 } ? 8 : 4, thick = call ? 6 : 4; (s.Dot.Width, s.Dot.Height) = Horizontal ? (wide, thick) : (thick, wide); s.Dot.Opacity = active || call ? 1 : 0.75; Position(s);
    }
    nint marked;

    /// <summary>Windows+1…9: lo mismo que pulsar ese icono.</summary>
    /// <param name="number">0 es el primero después del botón del menú.</param>
    public static void Press(int number) { var d = docks.FirstOrDefault(d => d.monitor.Contains(System.Windows.Forms.Cursor.Position)) ?? docks.FirstOrDefault(); if (d?.Numbered.ElementAtOrDefault(number) is { } s) d.Click(s, false); }
    IEnumerable<Slot> Numbered => slots.Where(s => s.Path != "nova:start");

    void ShowPreview(Slot s)
    {
        if (!S.ShowPreviews || s.App is null || menuOpen || slideTarget != 0 || !s.Box.IsMouseOver || Mouse.LeftButton == MouseButtonState.Pressed) return;
        preview?.Close(); label.Visibility = Visibility.Hidden;
        var c = s.Box.PointToScreen(new(s.Box.ActualWidth / 2, s.Box.ActualHeight / 2)); double away = (S.IconSize * (S.Magnify - 0.5) + 14) * VisualTreeHelper.GetDpi(this).DpiScaleX;
        var at = S.Edge switch { DockEdge.Bottom => new Point(c.X, c.Y - away), DockEdge.Top => new(c.X, c.Y + away), DockEdge.Left => new(c.X + away, c.Y), _ => new(c.X - away, c.Y) };
        var p = preview = new(s.App, at, S.Edge, () => s.Box.IsMouseOver); p.Closed += (_, _) => { if (preview == p) preview = null; }; p.Show();
    }

    FrameworkElement Separator(DockItem? item)
    {
        var line = new Border { Width = Horizontal ? 1 : S.IconSize * 0.6, Height = Horizontal ? S.IconSize * 0.6 : 1, Margin = Horizontal ? new(7, 0, 7, 0) : new(0, 7, 0, 7) }.Res(Border.BackgroundProperty, "GlassLine");
        var hit = new Border { Child = line, Background = Brushes.Transparent };
        if (item is not null) hit.ContextMenu = Make.Menu(Make.Item("Quitar separador", () => { S.Items.Remove(item); Changed(); }, "\uE711"));
        return hit;
    }

    void Add(string path, string name, DockItem? pinned, RunningApp? app)
    {
        double size = S.IconSize;
        var picture = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var dot = new Rectangle { Width = 4, Height = 4, RadiusX = 2, RadiusY = 2, Visibility = app is null ? Visibility.Hidden : Visibility.Visible }.Res(Shape.FillProperty, "Accent");
        var box = new DockButton { Width = size, Height = size, Margin = Horizontal ? new(5, 0, 5, 0) : new(0, 5, 0, 5), Background = Brushes.Transparent, Children = { picture, dot } };
        AutomationProperties.SetName(box, name); AutomationProperties.SetHelpText(box, app is null ? "" : "Abierta");
        var slot = new Slot { Path = path, Name = name, Pinned = pinned, App = app, Box = box, Picture = picture, Dot = dot };
        box.Pressed = () => Click(slot, false);
        Mark(slot); Position(slot);
        Point? grab = null;
        box.MouseEnter += (_, _) => { hovered = slot; hover.Stop(); if (app is not null) hover.Start(); };
        box.MouseLeave += (_, _) => { hovered = null; hover.Stop(); };
        box.MouseLeftButtonDown += (_, _) => { hover.Stop(); preview?.Close(); };
        box.MouseLeftButtonDown += (_, e) => grab = e.GetPosition(this);
        box.MouseMove += (_, e) =>
        {
            if (grab is not { } g || pinned is null || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - g).Length < 8) return;
            grab = null; DragDrop.DoDragDrop(box, new DataObject("nova-dock", pinned), DragDropEffects.Move);
        };
        box.MouseLeftButtonUp += (_, _) => { if (grab is null) return; grab = null; Bounce(slot); Click(slot, Keyboard.Modifiers == ModifierKeys.Shift); };
        box.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) Click(slot, true); };
        box.ContextMenuOpening += (_, e) => { e.Handled = true; hover.Stop(); preview?.Close(); var m = slot.Path == "nova:start" ? StartMenu() : MenuOf(slot); menuOpen = true; m.Closed += (_, _) => menuOpen = false; m.IsOpen = true; };
        box.ContextMenu = new();
        slots.Add(slot); strip.Children.Add(box);
        _ = LoadIcon(slot);
    }

    static async Task LoadIcon(Slot s)
    {
        if (NovaTile(s.Path) is { } tile) { s.Picture.Source = tile; return; }
        if (await NetPath.FolderExists(s.Path)) { s.Picture.Source = FolderArt.Image; return; }
        s.Picture.Source = await Icons.LoadAsync(s.Path, 128) ?? Tile("\uE7C3", Color.FromRgb(90, 98, 115));
    }

    internal static ImageSource? NovaTile(string path) => path switch
    {
        "nova:start" => App.IconImage.Decoder.Frames.MaxBy(f => f.PixelWidth),
        "nova:quick" => Tile("\uE721", Color.FromRgb(20, 160, 150)), _ => Modules.Find(path)?.Tile,
    };

    internal static ImageSource Tile(string glyph, Color c)
    {
        var g = new DrawingGroup();
        var light = Color.FromRgb((byte)Math.Min(255, c.R + 45), (byte)Math.Min(255, c.G + 45), (byte)Math.Min(255, c.B + 45));
        g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new(0, 0, 48, 48))));
        g.Children.Add(new GeometryDrawing(new LinearGradientBrush(light, c, 60), null, new RectangleGeometry(new(3, 3, 42, 42), 11, 11)));
        var text = new FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface((FontFamily)Application.Current.Resources["Glyphs"], FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 22, Brushes.White, 1);
        g.Children.Add(new GeometryDrawing(Brushes.White, null, text.BuildGeometry(new(24 - text.Width / 2, 24 - text.Height / 2))));
        var i = new DrawingImage(g); i.Freeze(); return i;
    }

    static readonly Dictionary<string, string?> Targets = new(StringComparer.OrdinalIgnoreCase);
    static bool Matches(string item, RunningApp app)
    {
        if (item.Equals(app.Launch, StringComparison.OrdinalIgnoreCase) || item.Equals(app.Exe, StringComparison.OrdinalIgnoreCase)) return true;
        bool store = item.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase);
        if (store && app.AppId is not null && item[17..].Equals(app.AppId, StringComparison.OrdinalIgnoreCase)) return true;
        if (!Targets.TryGetValue(item, out var target)) Targets[item] = target = store ? AppTarget(item) : item.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? LinkTarget(item) : null;
        return target is not null && target.Equals(app.Exe, StringComparison.OrdinalIgnoreCase);
    }
    static string? LinkTarget(string lnk) { try { dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; return sh.CreateShortcut(lnk).TargetPath as string; } catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return null; } }
    static string? AppTarget(string path) { try { dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!; return sh.NameSpace("shell:AppsFolder").ParseName(path[17..])?.ExtendedProperty("System.Link.TargetParsingPath") as string; } catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return null; } }

    // ---------- Acciones ----------

    /// <summary>La última ventana en uso que no es el dock: los lectores de pantalla y el control por voz lo activan al pulsarlo.</summary>
    nint lastFront;
    async void Click(Slot s, bool newWindow)
    {
        if (s.App is not null && !newWindow) { var front = Native.GetForegroundWindow(); WindowTracker.Activate(s.App, front == new WindowInteropHelper(this).Handle ? lastFront : front); return; }
        switch (s.Path)
        {
            case "nova:start": App.ToggleMenu(); break;
            case "nova:quick": App.ToggleQuick(); break;
            case var id when Modules.Find(id) is { } m: m.Open(); break;
            default: if (await NetPath.FolderExists(s.Path)) (await FolderMenu(s.Path)).IsOpen = true; else Launch.Open(s.Path); break;
        }
    }

    /// <summary>Una carpeta en el dock se despliega con lo último que ha entrado en ella.</summary>
    static async Task<ContextMenu> FolderMenu(string folder)
    {
        var m = new ContextMenu();
        try
        {
            foreach (var e in await Task.Run(() => Core.Files.DirectoryLister.List(folder).Where(e => !e.IsHidden).OrderByDescending(e => e.Modified).Take(18).ToList()))
            {
                var item = Make.Item(e.Name.Length > 48 ? e.Name[..46] + "…" : e.Name, () => { if (e.IsDirectory) App.OpenFiles(e.Path); else Launch.Open(e.Path); });
                var icon = new Image { Width = 18, Height = 18, Source = e.IsDirectory ? FolderArt.Image : null }; item.Icon = icon;
                if (!e.IsDirectory) _ = Load(icon, e.Path);
                m.Items.Add(item);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Carpeta del dock", ex); }
        if (m.Items.Count > 0) m.Items.Add(new Separator());
        m.Items.Add(Make.Item("Abrir en NOVA Files", () => App.OpenFiles(folder), "\uE838"));
        return m;
        static async Task Load(Image i, string p) => i.Source = await Icons.LoadAsync(p, 32, false);
    }

    static ContextMenu StartMenu() => Make.Menu(
        Make.Item("Menú de NOVA", App.ToggleMenu, "\uE71D"), Make.Item("Buscar…", () => App.ToggleQuick(), "\uE721"), Make.Item("Centro de control", App.ToggleCenter, "\uE9E9"), new Separator(),
        Make.Item("Administrador de tareas", () => Launch.Open("taskmgr.exe"), "\uE9D9"), Make.Item("Configuración de Windows", () => Launch.Open("ms-settings:"), "\uE713"),
        Make.Item("Terminal", () => Launch.Terminal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "\uE756"), Make.Item("Mostrar el escritorio", () => Native.Press(0x5B, 0x44), "\uE7F4"),
        Taskbar.Replaced ? Make.Item("Mostrar la barra de Windows un momento", Taskbar.Peek, "\uE75B") : null, new Separator(),
        Make.Sub("Apagar o cerrar sesión", "\uE7E8", [.. Power.All.Select(p => Make.Item(p.Name, p.Run, p.Glyph))]), Make.Item("Ajustes de NOVA", () => App.ShowSettings(), "\uE713"));

    ContextMenu MenuOf(Slot s) => Make.Menu(
        Make.Item(s.App is null ? "Abrir" : "Ir a la ventana", () => Click(s, false), "\uE8A7"),
        s.App is { Windows.Count: > 1 } ? Make.Sub("Ventanas", "\uE737", [.. s.App.Windows.Select(h => Make.Item(Native.Title(h) is { Length: > 60 } t ? t[..58] + "…" : Native.Title(h), () => WindowTracker.Focus(h)))]) : null,
        s.App is not null && !s.Path.StartsWith("nova:") ? Make.Item("Abrir otra ventana", () => Click(s, true), "\uE78B") : null,
        Path.GetExtension(s.Path).ToLowerInvariant() is ".exe" or ".lnk" ? Make.Item("Ejecutar como administrador", () => Launch.Open(s.Path, verb: "runas"), "\uE7EF") : null,
        s.Path.StartsWith("nova:") || s.Path.StartsWith("shell:") ? null : Make.Item("Mostrar en NOVA Files", () => App.OpenFiles(s.Path), "\uE8DA"), new Separator(),
        s.Pinned is null ? Make.Item("Mantener en el dock", () => App.PinToDock(s.Path, s.Name), "\uE718") : Make.Item("Quitar del dock", () => { S.Items.Remove(s.Pinned); Changed(); }, "\uE77A"),
        s.App is not null ? Make.Item(s.App.Windows.Count > 1 ? $"Cerrar {s.App.Windows.Count} ventanas" : "Cerrar ventana", () => { foreach (var h in s.App.Windows) Native.PostMessage(h, 0x10, 0, 0); StayAll(); }, "\uE711") : null,
        s.App is not null && !s.Path.StartsWith("nova:") ? Make.Item("Finalizar tarea", () => { Tasks.End(s.App); StayAll(); }, "\uE74D") : null, new Separator(),
        Make.Item("Ajustes del dock…", () => App.ShowSettings("Dock"), "\uE713"));

    void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var p = e.GetPosition(strip); double at = Horizontal ? p.X : p.Y;
        // Posición entre los fijados según dónde se suelta.
        int index = S.Items.Count;
        foreach (var s in slots.Where(s => s.Pinned is not null)) { var o = s.Box.TranslatePoint(new(), strip); if (at < (Horizontal ? o.X : o.Y) + S.IconSize / 2) { index = S.Items.IndexOf(s.Pinned!); break; } }
        if (e.Data.GetData("nova-dock") is DockItem moved) { int old = S.Items.IndexOf(moved); if (old < 0) return; S.Items.RemoveAt(old); S.Items.Insert(index > old ? index - 1 : index, moved); }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files) foreach (var f in files.Where(f => S.Items.All(i => !i.Path.Equals(f, StringComparison.OrdinalIgnoreCase)))) S.Items.Insert(Math.Min(index++, S.Items.Count), new() { Path = f, Name = Path.GetFileNameWithoutExtension(f) is { Length: > 0 } n ? n : f });
        Changed();
    }

    // ---------- Colocación ----------

    public void Place()
    {
        if (!IsLoaded) return;
        var screen = Displays.Find(key) ?? Displays.Primary;
        area = screen.WorkingArea; monitor = screen.Bounds;
        double size = S.IconSize, thick = size + 22, grow = size * (S.Magnify - 1), across = thick + S.Margin + grow + 44;
        double along = (size + 10) * slots.Count + 80 + (S.ShowStatus ? BellShown ? 160 : 100 : 0) + grow * 4 + 40 * S.Items.Count(i => i.Separator);
        plate.Padding = Horizontal ? new(8, 9, 8, 11) : new(11, 8, 9, 8);
        plate.HorizontalAlignment = S.Edge switch { DockEdge.Left => HorizontalAlignment.Left, DockEdge.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        plate.VerticalAlignment = S.Edge switch { DockEdge.Top => VerticalAlignment.Top, DockEdge.Bottom => VerticalAlignment.Bottom, _ => VerticalAlignment.Center };
        plate.Margin = S.Edge switch { DockEdge.Top => new(0, S.Margin, 0, 0), DockEdge.Bottom => new(0, 0, 0, S.Margin), DockEdge.Left => new(S.Margin, 0, 0, 0), _ => new(0, 0, S.Margin, 0) };
        trigger.HorizontalAlignment = Horizontal ? HorizontalAlignment.Stretch : plate.HorizontalAlignment; trigger.VerticalAlignment = Horizontal ? plate.VerticalAlignment : VerticalAlignment.Stretch;
        trigger.Width = Horizontal ? double.NaN : 3; trigger.Height = Horizontal ? 3 : double.NaN;

        var h = new WindowInteropHelper(this).Handle;
        Native.MoveToMonitor(h, area);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Min(area.Width, (Horizontal ? along : across) * dpi), t = (int)Math.Min(area.Height, (Horizontal ? across : along) * dpi);
        int x = S.Edge switch { DockEdge.Left => area.Left, DockEdge.Right => area.Right - w, _ => area.Left + (area.Width - w) / 2 }, y = S.Edge switch { DockEdge.Top => area.Top, DockEdge.Bottom => area.Bottom - t, _ => area.Top + (area.Height - t) / 2 };
        spot = new(x, y, w, t); Native.SetWindowPos(h, 0, x, y, w, t, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        trigger.Visibility = S.Hide == DockHide.Never ? Visibility.Collapsed : Visibility.Visible;
    }

    void Position(Slot s)
    {
        double size = S.IconSize, now = size * s.Scale;
        s.Picture.Width = s.Picture.Height = now;
        if (Horizontal) s.Box.Width = now; else s.Box.Height = now;
        // El icono crece hacia el centro de la pantalla, nunca hacia el borde.
        Canvas.SetLeft(s.Picture, S.Edge == DockEdge.Right ? size - now : 0); Canvas.SetTop(s.Picture, S.Edge == DockEdge.Bottom ? size - now : 0);
        Canvas.SetLeft(s.Dot, S.Edge switch { DockEdge.Left => -8, DockEdge.Right => size + 4, _ => (now - s.Dot.Width) / 2 }); Canvas.SetTop(s.Dot, S.Edge switch { DockEdge.Top => -7, DockEdge.Bottom => size + 4, _ => (now - s.Dot.Height) / 2 });
    }

    // ---------- Animación ----------

    void Magnify(MouseEventArgs e)
    {
        var p = e.GetPosition(strip); double at = Horizontal ? p.X : p.Y; Slot? over = null; double best = double.MaxValue;
        foreach (var s in slots)
        {
            var o = s.Box.TranslatePoint(new(), strip); double centre = Horizontal ? o.X + s.Box.Width / 2 : o.Y + s.Box.Height / 2, d = Math.Abs(at - centre), reach = S.IconSize * 2.4;
            s.Target = !App.Settings.Animations || d > reach ? 1 : 1 + (S.Magnify - 1) * (0.5 + 0.5 * Math.Cos(Math.PI * d / reach));
            if (d < best) { best = d; over = s; }
        }
        if (S.ShowLabels && preview is null && over is not null && best < S.IconSize && plate.IsMouseOver)
        {
            int n = WinKeyState.TakesDigits ? Numbered.ToList().IndexOf(over) : -1; labelText.Text = n is >= 0 and < 9 ? $"{over.Name}   ·   Win+{n + 1}" : over.Name; label.Visibility = Visibility.Visible; label.Measure(new(400, 60));
            var c = over.Box.TranslatePoint(new(over.Box.Width / 2, over.Box.Height / 2), overlay); double big = S.IconSize * (S.Magnify - 0.5) + 14;
            Canvas.SetLeft(label, S.Edge switch { DockEdge.Left => c.X + big, DockEdge.Right => c.X - big - label.DesiredSize.Width, _ => Math.Max(0, c.X - label.DesiredSize.Width / 2) });
            Canvas.SetTop(label, S.Edge switch { DockEdge.Top => c.Y + big, DockEdge.Bottom => Math.Max(0, c.Y - big - label.DesiredSize.Height), _ => c.Y - label.DesiredSize.Height / 2 });
        }
        else label.Visibility = Visibility.Hidden;
        Animate();
    }

    static void Bounce(Slot s) => s.Scale *= 0.82;

    void Animate() { if (animating) return; animating = true; CompositionTarget.Rendering += Frame; }

    void Frame(object? sender, EventArgs e)
    {
        bool moving = false; double k = App.Settings.Animations ? 0.28 : 1;
        foreach (var s in slots) { var d = s.Target - s.Scale; if (Math.Abs(d) < 0.004) { if (s.Scale == s.Target) continue; s.Scale = s.Target; } else { s.Scale += d * k; moving = true; } Position(s); }
        double current = Horizontal ? slide.Y : slide.X, left = slideTarget - current;
        if (Math.Abs(left) > 0.4) { current += left * (App.Settings.Animations ? 0.22 : 1); moving = true; } else current = slideTarget;
        if (Horizontal) slide.Y = current; else slide.X = current;
        if (moving) return;
        CompositionTarget.Rendering -= Frame; animating = false; // en reposo, cero trabajo
    }

    // ---------- Ocultación y ventanas abiertas ----------

    void OnTick()
    {
        if (!IsLoaded) return;
        var front = Native.GetForegroundWindow();
        // Vale cualquier punto del borde, no solo donde está el dock, y al salir da tiempo a llegar hasta él.
        Native.GetCursorPos(out var c); double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; var m = Taskbar.Replaced ? monitor : area; var now = DateTime.Now; bool hidden = slideTarget != 0;
        bool atEdge = m.Contains(c.X, c.Y) && (S.Edge switch { DockEdge.Bottom => m.Bottom - 1 - c.Y, DockEdge.Top => c.Y - m.Top, DockEdge.Left => c.X - m.Left, _ => m.Right - 1 - c.X }) <= 3 * dpi;
        touching = atEdge ? touching ?? now : null; if (atEdge) atEdgeLast = now;
        // Escondido, el ratón se mira ocho veces por segundo; repasar las ventanas cuesta mucho más y basta con dos.
        if (hidden && !atEdge && front == marked && now - checkedAt < TimeSpan.FromMilliseconds(450)) return;
        checkedAt = now;
        if (front != 0 && front != new WindowInteropHelper(this).Handle) lastFront = front;
        if (attention.Remove(front) | marked != front) { marked = front; foreach (var s in slots) Mark(s); }
        if (S.ShowStatus && !status.IsMouseOver) UpdateClock();
        // Con el fondo activo pero debajo de las ventanas, un vídeo a pantalla completa en este monitor sigue tapándolo todo; con Win+D, no.
        bool desk = WindowTracker.IsDesktop(front), panel = App.PanelOn(monitor); nint top = desk && WindowTracker.DesktopRaised(front) ? 0 : WindowTracker.TopOn(monitor, front);
        bool full = !panel && WindowTracker.IsFullscreen(top, monitor);
        if (full != !IsVisible) { if (full) Hide(); else Show(); }
        if (full) return;

        var h = new WindowInteropHelper(this).Handle; Native.GetWindowRect(h, out var w);
        double thick = (S.IconSize + 24 + S.Margin) * dpi;
        var zone = S.Edge switch { DockEdge.Bottom => new Rect(w.Left, w.Bottom - thick, w.Width, thick), DockEdge.Top => new(w.Left, w.Top, w.Width, thick), DockEdge.Left => new(w.Left, w.Top, thick, w.Height), _ => new(w.Right - thick, w.Top, thick, w.Height) };
        bool wanted = menuOpen || now < stay || preview is not null || panel || (hidden ? atEdge && now - touching > TimeSpan.FromMilliseconds(150) : zone.Contains(c.X, c.Y) || now - atEdgeLast < TimeSpan.FromSeconds(1.2));
        bool hide = !wanted && S.Hide switch
        {
            DockHide.Always => true,
            DockHide.Smart => !desk && top != 0 && top != h && Native.DwmGetWindowAttribute(top, 9, out RECT f, 16) == 0 && new Rect(f.Left, f.Top, f.Width, f.Height).IntersectsWith(zone),
            _ => false,
        };
        double away = S.IconSize + 60 + S.Margin, target = hide ? S.Edge is DockEdge.Bottom or DockEdge.Right ? away : -away : 0;
        if (target != slideTarget) { if (target == 0) Raise(h); slideTarget = target; label.Visibility = Visibility.Hidden; Animate(); }
        tick.Interval = TimeSpan.FromMilliseconds(hidden || atEdge ? 120 : 500);

        if (++ticks % 4 != 0 || IsMouseOver) return;
        var open = Running(0.9);
        if (open.Count != running.Count || open.Zip(running).Any(z => z.First.Launch != z.Second.Launch || !z.First.Windows.SequenceEqual(z.Second.Windows)))
        {
            // Mismo conjunto en otro orden (cambió el foco): no hace falta reconstruir.
            var before = running.ToDictionary(r => r.Launch, r => r.Windows.Order().ToList());
            running = open;
            if (open.Count != before.Count || open.Any(n => !before.TryGetValue(n.Launch, out var o) || !o.SequenceEqual(n.Windows.Order()))) Rebuild();
        }
    }
}

/// <summary>Icono del dock como botón para lectores de pantalla y control por voz.</summary>
sealed class DockButton : Canvas
{
    public Action? Pressed;
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(DockButton owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
        public void Invoke() => owner.Dispatcher.BeginInvoke(() => owner.Pressed?.Invoke());
    }
}
