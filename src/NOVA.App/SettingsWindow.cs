using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nova.App.Desktop;
using Nova.App.Files;
using System.IO;
using Nova.App.Media;
using Nova.Core.Media;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.App.Tools;
using Nova.Core;

namespace Nova.App;

/// <summary>Ajustes. Cada control se aplica al momento: no hay botón de guardar.</summary>
public sealed class SettingsWindow : NovaWindow
{
    static Settings S => App.Settings;
    static Look L => App.Settings.Look;
    readonly ContentControl page = new() { Focusable = false };
    readonly StackPanel nav = new() { Width = 200, Margin = new(12, 4, 8, 12) };
    /// <summary>Las palabras son para el buscador: en minúsculas y sin acentos.</summary>
    internal static readonly (string Name, string Glyph, string Words, Func<SettingsWindow, UIElement> Build)[] Pages =
    [
        ("Escritorio", "\uE7F4", "iconos barra de tareas tecla windows modos restaurar original arranque inicio", w => w.DesktopPage()),
        ("Apariencia", "\uE790", "tema color acento redondeo transparencia oscuro claro animaciones", w => w.LookPage()),
        ("Fondos", "\uEB9F", "fondo pantalla wallpaper video gif rotacion monitor", w => w.WallpaperPage()),
        ("Dock", "\uE75B", "barra iconos tamano ampliacion ocultar borde", w => w.DockPage()),
        ("Widgets", "\uE71D", "reloj calendario tiempo notas cuadricula aplicaciones", w => w.WidgetPage()),
        ("Espacios", "\uE821", "perfil modo trabajo gaming workspace", w => w.SpacesPage()),
        ("Ventanas", "\uE737", "disenos zonas perfiles atajo separacion recordar", w => w.WindowsPage()),
        ("Explorador", "\uE8B7", "files archivos carpeta vista atajo", w => w.FilesPage()),
        ("Buscador", "\uE721", "lanzador atajo recientes web portapapeles", w => w.QuickPage()),
        ("Portapapeles", "\uE77F", "historial copiar pegar privacidad caducar cifrado contrasenas", w => w.ClipsPage()),
        ("Multimedia", "\uE8B2", "musica videos fotos peliculas biblioteca carpetas subtitulos reproductor", w => w.MediaPage()),
        ("Capturas", "\uE722", "captura pantalla recorte anotar atajo carpeta herramientas", w => w.CapturePage()),
        ("Notificaciones", "\uEA8F", "avisos no molestar horas tranquilas", w => w.NoticePage()),
        ("Automatizar", "\uE945", "reglas descargas ordenar", w => w.AutoPage()),
        ("Actualizar", "\uE895", "version registros copia novedades", w => w.UpdatePage()),
    ];
    string current = "";

    protected override string DockId => "nova:settings";
    public SettingsWindow() : base("Ajustes de NOVA", 980, 700)
    {
        Icon = App.IconImage;
        var body = new DockPanel(); DockPanel.SetDock(nav, Dock.Left); body.Children.Add(nav); body.Children.Add(page);
        Content = body;
        Open("Escritorio");
    }

    public void Open(string name)
    {
        var p = Pages.FirstOrDefault(p => p.Name == name); if (p.Name is null) p = Pages[0];
        current = p.Name; nav.Children.Clear();
        foreach (var (n, glyph, _, _) in Pages)
        {
            var g = Make.Glyph(glyph, 15, n == current ? "Accent" : "Dim"); g.Width = 30;
            var b = Make.Button(n, () => Open(n), ""); b.Content = Make.Row(0, g, Make.Text(n, 13.5, bold: n == current)); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(8, 9, 8, 9);
            if (n == current) b.Res(BackgroundProperty, "Raised");
            nav.Children.Add(b);
        }
        page.Content = p.Build(this);
    }
    void Refresh() => Open(current);

    // ---------- Piezas ----------

    static UIElement Page(string title, string about, params UIElement[] items)
    {
        var h = Make.Text(title, 26, bold: true); h.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); var a = Make.Text(about, 13, dim: true, wrap: true); a.Margin = new(0, 4, 0, 18);
        var s = new StackPanel { Margin = new(20, 4, 28, 28), MaxWidth = 760 }; s.Children.Add(h); s.Children.Add(a);
        foreach (var i in items) { if (i is Grid { Children.Count: 0 }) continue; if (i is FrameworkElement f && f.Margin == default) f.Margin = new(0, 0, 0, 10); s.Children.Add(i); }
        return Make.Scroll(s);
    }

    static Border Row(string title, string? about, FrameworkElement control)
    {
        AutomationProperties.SetName(control, title); control.VerticalAlignment = VerticalAlignment.Center;
        var left = about is null ? (UIElement)Make.Text(title, 13.5) : Make.Column(2, Make.Text(title, 13.5), Make.Text(about, 12, dim: true, wrap: true));
        ((FrameworkElement)left).VerticalAlignment = VerticalAlignment.Center; ((FrameworkElement)left).Margin = new(0, 0, 20, 0);
        return Make.Card(Make.Sides(left, control), new(16, 11, 16, 11));
    }

    static void Apply(bool desktop = true) { App.SaveSettings(); if (desktop) App.ApplyDesktop(); }

    /// <summary>Click no salta con lectores de pantalla ni control por voz; Checked sí.</summary>
    static void OnChange(CheckBox c, Action run) { c.Checked += (_, _) => run(); c.Unchecked += (_, _) => run(); }

    internal static Border Toggle(string title, string? about, bool value, Action<bool> set, bool desktop = true)
    { var c = new CheckBox { IsChecked = value }; OnChange(c, () => { set(c.IsChecked == true); Apply(desktop); }); return Row(title, about, c); }

    internal static Border Range(string title, string? about, double min, double max, double value, Func<double, string> show, Action<double> set, double step = 1, bool desktop = true)
    {
        var t = Make.Text(show(value), 12.5, dim: true); t.Width = 58; t.TextAlignment = TextAlignment.Right; var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = 190, SmallChange = step, LargeChange = step * 4, TickFrequency = step, IsSnapToTickEnabled = true };
        AutomationProperties.SetName(s, title); s.ValueChanged += (_, e) => { set(e.NewValue); t.Text = show(e.NewValue); Apply(desktop); };
        return Row(title, about, Make.Row(8, s, t));
    }

    internal static Border Choice<T>(string title, string? about, (string Name, T Value)[] options, T value, Action<T> set, bool desktop = true)
    { var c = new ComboBox { ItemsSource = options.Select(o => o.Name).ToList(), SelectedIndex = Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.Value, value)) }; c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) { set(options[c.SelectedIndex].Value); Apply(desktop); } }; return Row(title, about, c); }

    static Border TextRow(string title, string? about, string value, string hint, Action<string> set, double width = 220)
    { var t = new TextBox { Text = value, Tag = hint, Width = width }; void Commit() { if (t.Text != value) { value = t.Text; set(t.Text); Apply(false); App.RaiseSettings(); } } t.LostKeyboardFocus += (_, _) => Commit(); t.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); }; return Row(title, about, t); }

    static Border ActionRow(string title, string? about, string button, Action run) => Row(title, about, Make.Button(button, run));
    static string Pct(double v) => $"{v * 100:0} %";

    // ---------- Páginas ----------

    UIElement DesktopPage() => Page("Escritorio", "Todo lo que cambia aquí se puede deshacer. NOVA guarda cómo estaba tu escritorio antes de tocarlo.",
        Toggle("Ocultar los iconos del escritorio", "Tus archivos siguen en la carpeta Escritorio; solo dejan de verse.", L.HideDesktopIcons, v => L.HideDesktopIcons = v),
        Toggle("Sustituir la barra de Windows", "Solo se ve el dock de NOVA. La barra vuelve al cerrar NOVA, y puedes verla un momento con clic derecho en el botón del menú.", S.ReplaceTaskbar, v => { S.ReplaceTaskbar = v; if (v) L.Dock.Enabled = true; Dispatcher.BeginInvoke(Refresh); }),
        ActionRow("Reparar el escritorio", "Si el dock, los widgets o la tecla Windows no responden, los vuelve a montar sin cambiar nada tuyo.", "Reparar", App.Repair),
        S.ReplaceTaskbar && L.Dock.Enabled ? new Grid() : Toggle("Ocultar la barra de tareas automáticamente", "Aparece al llevar el ratón al borde. Combina bien con el dock.", L.AutoHideTaskbar, v => L.AutoHideTaskbar = v),
        Toggle("Tecla Windows para el menú de NOVA", "Windows+A abre el centro de control. Las demás combinaciones siguen igual y Ctrl+Esc abre el Inicio de Windows.", S.WinKeyMenu, v => S.WinKeyMenu = v),
        ActionRow("Ordenar los archivos del escritorio", "Los agrupa en carpetas por tipo. Primero verás qué se mueve y después podrás deshacerlo.", "Ordenar…", () => new Tools.OrganizeWindow(this, KnownFolders.All[0].Path).ShowDialog()),
        Toggle("Iniciar NOVA con Windows", "Arranca de los primeros y con prioridad, sin abrir ventanas.", S.StartWithWindows, v => { S.StartWithWindows = v; DesktopShell.SetStartup(v); }, false),
        Toggle("Animaciones", "Breves y solo mientras interactúas.", S.Animations, v => S.Animations = v, false),
        ActionRow("Volver a mi escritorio original", "Recupera fondo, iconos y barra de tareas, y apaga dock y widgets.", "Restaurar", () => { if (Dialogs.Confirm(this, "Restaurar escritorio", "Volverás al fondo, los iconos y la barra de tareas que tenías antes de NOVA. Tus espacios guardados no se borran.", "Restaurar")) { App.RestoreOriginal(); Refresh(); } }));

    UIElement LookPage()
    {
        var themes = new WrapPanel { Margin = new(-5, 0, -5, 12) };
        foreach (var t in Theme.All)
        {
            bool custom = t.Name == "Custom"; Brush B(string hex) => new SolidColorBrush(Theme.Parse(custom ? L.CustomBackground : hex));
            var dots = Make.Row(5, new[] { t.Text, t.Dim }.Select(x => (UIElement)new Border { Width = 30, Height = 5, CornerRadius = new(2.5), Background = custom ? Brushes.Gray : B(x) }).Append(new Border { Width = 14, Height = 14, CornerRadius = new(7), Background = new SolidColorBrush(Theme.Parse(custom ? L.Accent : t.Accent)) }).ToArray());
            var art = new Border { Width = 150, Height = 74, CornerRadius = new(10), Background = B(t.Bg), Child = new Border { Margin = new(12, 12, 12, 12), CornerRadius = new(7), Padding = new(10), Background = B(t.Panel), Child = dots } };
            var b = Make.Button(t.Name, () => { L.Theme = t.Name; if (!custom) L.Accent = t.Accent; Apply(); Refresh(); }, ""); b.Margin = new(4); b.Padding = new(6); b.Content = Make.Column(6, art, Make.Text(custom ? "A tu gusto" : t.Name, 12.5, bold: L.Theme == t.Name));
            if (L.Theme == t.Name) { b.BorderThickness = new(1.5); b.Res(BorderBrushProperty, "Accent"); }
            themes.Children.Add(b);
        }
        var colors = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in new[] { "#7C8CFF", "#4C9BFF", "#00BFB2", "#5CC98B", "#E0B341", "#F08A4B", "#EF5E6F", "#E26BB5", "#A97BFF", "#C9CED8" })
        {
            var b = Make.Button("Color " + c, () => { L.Accent = c; Apply(); Refresh(); }, ""); b.Padding = new(4); b.Content = new Border { Width = 22, Height = 22, CornerRadius = new(11), Background = new SolidColorBrush(Theme.Parse(c)), BorderThickness = new(L.Accent == c ? 2.5 : 0) }.Res(Border.BorderBrushProperty, "Text"); colors.Children.Add(b);
        }
        return Page("Apariencia", "Elige un tema y ajústalo a tu gusto. Afecta al explorador, el dock, los widgets y el lanzador.", themes,
            Row("Color de acento", null, colors),
            TextRow("Otro color de acento", "En formato hexadecimal.", L.Accent, "#7C8CFF", v => { L.Accent = v; App.ApplyDesktop(); Refresh(); }, 120),
            L.Theme == "Custom" ? TextRow("Color de fondo", "NOVA calcula el resto para que siempre se lea bien.", L.CustomBackground, "#14161C", v => { L.CustomBackground = v; App.ApplyDesktop(); Refresh(); }, 120) : new Grid(),
            Range("Redondeo de esquinas", null, 0, 28, L.CornerRadius, v => $"{v:0} px", v => L.CornerRadius = v),
            Range("Opacidad de los widgets", "Más bajo, más se ve el fondo.", 0.05, 1, L.WidgetOpacity, Pct, v => L.WidgetOpacity = Math.Round(v, 2), 0.05));
    }

    string? wallMonitor;
    UIElement WallpaperPage()
    {
        var w = L.Wallpaper; var screens = Displays.All.ToList(); bool each = w.DifferentPerMonitor && screens.Count > 1;
        // El número es el mismo que en el dock; el orden, el de la mesa.
        var monitors = each ? DesktopShell.Monitors().Select(m => { int i = screens.FindIndex(s => s.Bounds.Left == m.Bounds.Left && s.Bounds.Top == m.Bounds.Top); return (m.Id, m.Bounds, Number: i + 1, Main: i >= 0 && screens[i].Primary); }).OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList() : [];
        var main = monitors.FirstOrDefault(m => m.Main).Id ?? monitors.FirstOrDefault().Id;
        if (monitors.All(m => m.Id != wallMonitor)) wallMonitor = main;
        var shown = wallMonitor is null ? w : w.For(wallMonitor);

        async Task Use(Action<WallpaperChoice> change)
        {
            change(wallMonitor is null ? w : w.Edit(wallMonitor, main!, monitors.Select(m => m.Id))); Apply(false); var applied = Wallpapers.ApplyAsync(w); Refresh();
            await applied; if (shown.Mode == WallpaperMode.Video || w.Monitors.Values.Append(w).Any(c => c.Mode == WallpaperMode.Video)) if (current == "Fondos") Refresh(); // ya está hecha la miniatura del vídeo
        }

        var pick = new WrapPanel { Margin = new(-4, 0, -4, 8) };
        foreach (var m in monitors)
        {
            var img = new Border { Height = 96, Width = Math.Clamp(96.0 * m.Bounds.Width / m.Bounds.Height, 54, 260), CornerRadius = new(8) }.Res(Border.BackgroundProperty, "Raised"); _ = Fill(img, w.For(m.Id));
            var title = $"Monitor {m.Number}" + (m.Main ? " (principal)" : ""); bool on = m.Id == wallMonitor;
            var b = Make.Button(on ? title + ", elegido" : title, () => { wallMonitor = m.Id; Refresh(); }, ""); b.Padding = new(5); b.Margin = new(4); b.Content = Make.Column(6, img, Make.Text(title, 12.5, dim: !on, bold: on));
            if (on) { b.BorderThickness = new(1.5); b.Res(BorderBrushProperty, "Accent"); }
            pick.Children.Add(b);
        }

        var grid = new WrapPanel { Margin = new(-5, 0, -5, 12) };
        if (shown.Mode == WallpaperMode.Video)
        {
            var img = new Border { Width = 160, Height = 92, CornerRadius = new(10) }.Res(Border.BackgroundProperty, "Raised"); _ = Fill(img, shown);
            var name = Make.Text(System.IO.Path.GetFileNameWithoutExtension(shown.Path), 12.5); name.MaxWidth = 160; name.TextTrimming = TextTrimming.CharacterEllipsis;
            grid.Children.Add(new Border { Padding = new(5), Margin = new(4), BorderThickness = new(1.5), CornerRadius = new(12), Child = Make.Column(6, img, name) }.Res(Border.BorderBrushProperty, "Accent"));
        }
        foreach (var s in Wallpapers.Styles)
        {
            var img = new Border { Width = 160, Height = 92, CornerRadius = new(10) }.Res(Border.BackgroundProperty, "Raised"); _ = Fill(img, new() { Mode = WallpaperMode.Generated, Style = s.Name });
            var b = Make.Button("Fondo " + s.Name, () => _ = Use(c => { c.Mode = WallpaperMode.Generated; c.Style = s.Name; }), ""); b.Padding = new(5); b.Margin = new(4); b.Content = Make.Column(6, img, Make.Text(s.Name, 12.5));
            if (shown.Mode == WallpaperMode.Generated && shown.Style == s.Name) { b.BorderThickness = new(1.5); b.Res(BorderBrushProperty, "Accent"); }
            grid.Children.Add(b);
        }

        void File(string filter, WallpaperMode mode) { var d = new Microsoft.Win32.OpenFileDialog { Filter = filter }; if (d.ShowDialog(this) == true) _ = Use(c => { c.Mode = mode; c.Path = d.FileName; }); }
        var next = Make.Button("Otra variación", () => Wallpapers.Next(wallMonitor), "Primary", "\uE8B1"); next.IsEnabled = shown.Mode is WallpaperMode.Generated or WallpaperMode.Folder;
        bool film = w.Mode == WallpaperMode.Video || monitors.Any(m => w.For(m.Id).Mode == WallpaperMode.Video);
        return Page("Fondos", "Los fondos de NOVA se dibujan a la resolución exacta de cada monitor.",
            screens.Count > 1 ? Toggle("Uno distinto en cada monitor", each ? "Elige un monitor y, debajo, su fondo." : "Podrás elegir el fondo de cada pantalla por separado.", w.DifferentPerMonitor, v => { w.DifferentPerMonitor = v; wallMonitor = null; _ = Wallpapers.ApplyAsync(w); Dispatcher.BeginInvoke(Refresh); }, false) : new Grid(),
            each ? pick : new Grid(), grid,
            Make.Row(8, next,
                Make.Button("Usar una imagen…", () => File("Imágenes|*.jpg;*.jpeg;*.png;*.bmp;*.webp", WallpaperMode.Image), "Soft", "\uEB9F"),
                Make.Button("Usar un vídeo o GIF…", () => File("Vídeos y GIF|*.mp4;*.m4v;*.mov;*.wmv;*.webm;*.mkv;*.avi;*.gif", WallpaperMode.Video), "Soft", "\uE714"),
                Make.Button("Usar una carpeta…", () => { if (Dialogs.PickFolder("Carpeta de fondos") is { } p) { if (w.RotateMinutes == 0) w.RotateMinutes = 60; _ = Use(c => { c.Mode = WallpaperMode.Folder; c.Path = p; }); } }, "Soft", "\uE8B7")),
            film ? Toggle("Parar los vídeos que no se ven", "En el monitor que tape una ventana, y en todos con algo a pantalla completa. Así no gasta mientras juegas.", w.PauseWhenCovered, v => w.PauseWhenCovered = v, false) : new Grid(),
            film ? Toggle("Parar los vídeos con batería", null, w.PauseOnBattery, v => w.PauseOnBattery = v, false) : new Grid(),
            Choice("Cambiar solo", "Pasa a otra imagen de la carpeta o a otra variación.", [("Nunca", 0), ("Cada 15 minutos", 15), ("Cada hora", 60), ("Cada 4 horas", 240), ("Cada día", 1440)], w.RotateMinutes, v => { w.RotateMinutes = v; _ = Wallpapers.ApplyAsync(w); }, false),
            ActionRow("Recuperar mi fondo anterior", "El que tenías antes de NOVA.", "Recuperar", () => { w.Clear(); Wallpapers.Stop(); DesktopShell.RestoreWallpapers(S); Apply(false); Refresh(); }));

        static async Task Fill(Border host, WallpaperChoice c) { if (await Modes.Picture(c) is { } i) host.Background = new ImageBrush(i) { Stretch = Stretch.UniformToFill }; }
    }

    UIElement DockPage()
    {
        var d = L.Dock; var screens = Displays.All;
        return Page("Dock", "Arrastra aplicaciones, carpetas o archivos encima para añadirlos. Arrastra dentro para reordenar.",
            Toggle("Mostrar el dock", null, d.Enabled, v => d.Enabled = v),
            Choice("Posición", null, [("Abajo", DockEdge.Bottom), ("Arriba", DockEdge.Top), ("Izquierda", DockEdge.Left), ("Derecha", DockEdge.Right)], d.Edge, v => d.Edge = v),
            screens.Count > 1 ? Toggle("En todos los monitores", "Un dock en cada uno, como la barra de Windows.", d.AllScreens, v => { d.AllScreens = v; Dispatcher.BeginInvoke(Refresh); }) : new Grid(),
            screens.Count > 1 && !d.AllScreens ? Choice("Monitor", "Si se desconecta, el dock pasa al principal hasta que vuelva.", [.. screens.Select((s, i) => ($"{i + 1} · {s.Bounds.Width} × {s.Bounds.Height}{(s.Primary ? " (principal)" : "")}", s.Key))], d.Screen, v => d.Screen = v) : new Grid(),
            Choice("Ocultar", "Inteligente: se aparta solo cuando una ventana lo tapa.", [("Nunca", DockHide.Never), ("Inteligente", DockHide.Smart), ("Siempre", DockHide.Always)], d.Hide, v => d.Hide = v),
            Range("Tamaño de los iconos", null, 28, 84, d.IconSize, v => $"{v:0} px", v => d.IconSize = v, 2),
            Range("Ampliación al pasar el ratón", null, 1, 2, d.Magnify, v => $"{v:0.00}×", v => d.Magnify = Math.Round(v, 2), 0.05),
            Range("Opacidad", null, 0.05, 1, d.Opacity, Pct, v => d.Opacity = Math.Round(v, 2), 0.05),
            Range("Separación del borde", null, 0, 40, d.Margin, v => $"{v:0} px", v => d.Margin = v),
            Toggle("Mostrar las aplicaciones abiertas", "Aunque no estén fijadas.", d.ShowRunning, v => d.ShowRunning = v),
            Toggle("Mostrar nombres", null, d.ShowLabels, v => d.ShowLabels = v),
            Toggle("Vista previa de las ventanas", "Al dejar el ratón sobre una aplicación abierta.", d.ShowPreviews, v => d.ShowPreviews = v),
            Toggle("Botón del menú de NOVA", null, d.ShowMenu, v => d.ShowMenu = v),
            Toggle("Reloj y centro de control", "La rueda del ratón sobre el reloj cambia el volumen.", d.ShowStatus, v => d.ShowStatus = v),
            ActionRow("Añadir una aplicación", null, "Elegir…", () => { var f = new Microsoft.Win32.OpenFileDialog { Filter = "Aplicaciones|*.exe;*.lnk;*.url|Todos los archivos|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), DereferenceLinks = false }; if (f.ShowDialog(this) == true) App.PinToDock(f.FileName); }));
    }

    UIElement WidgetPage()
    {
        var rows = new StackPanel();
        foreach (var k in Widgets.Single)
        {
            var c = new CheckBox { IsChecked = L.Widgets.Any(w => w.Type == k.Type && w.Enabled) }; AutomationProperties.SetName(c, k.Title);
            OnChange(c, () => { Widgets.Turn(k.Type, c.IsChecked == true); Apply(); });
            var r = Make.Sides(Make.Row(12, Make.Glyph(k.Glyph, 16, "Accent"), Make.Text(k.Title, 13.5)), c); r.Margin = new(0, 6, 0, 6); rows.Children.Add(r);
        }
        var groups = new StackPanel(); groups.Children.Add(Make.Text("Grupos de aplicaciones", 13.5, bold: true)); var about = Make.Text("Tus juegos, multimedia o programas de trabajo, juntos en el escritorio. Al activar uno por primera vez busca lo que ya tienes instalado.", 12, dim: true, wrap: true); about.Margin = new(0, 2, 0, 8); groups.Children.Add(about);
        foreach (var g in AppGroups.Presets.Select(p => p.Name).Union(S.AppGroups.Keys))
        {
            var c = new CheckBox { IsChecked = Groups.Shown(g), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(c, "Grupo " + g);
            OnChange(c, async () => { if (c.IsChecked == true) { await Groups.ShowAsync(g); Refresh(); } else { foreach (var w in L.Widgets.Where(w => w.Type == "apps" && w.Group == g)) w.Enabled = false; Apply(); } });
            var tools = Make.Row(4); if (S.AppGroups.TryGetValue(g, out var items)) { tools.Children.Add(Make.Button($"{items.Count} · Elegir…", () => new AppPicker(g) { Owner = this }.Show())); tools.Children.Add(Make.Icon("\uE74D", $"Eliminar {g}", () => { if (Dialogs.Confirm(this, "Eliminar grupo", $"Se quitará «{g}» de todos los espacios. Las aplicaciones siguen instaladas.", "Eliminar")) { Groups.Delete(g); Refresh(); } }, 13)); }
            if (L.Widgets.FirstOrDefault(w => w.Type == "apps" && w.Group == g && w.Enabled) is { } shown) { var o = Make.Button("Personalizar", () => CustomizeWindow.Show(shown, g), "Soft", "\uE9E9"); AutomationProperties.SetName(o, "Personalizar " + g); tools.Children.Insert(0, o); }
            tools.Children.Add(c); var r = Make.Sides(Make.Row(12, Make.Glyph(AppGroups.GlyphOf(g), 16, "Accent"), Make.Text(g, 13.5)), tools); r.Margin = new(0, 5, 0, 5); groups.Children.Add(r);
        }
        var create = Make.Button("Grupo nuevo…", async () => { if (Groups.AskName() is { } n) { await Groups.ShowAsync(n); Refresh(); } }, "Soft", "\uE710"); create.HorizontalAlignment = HorizontalAlignment.Left; create.Margin = new(0, 6, 0, 0); groups.Children.Add(create);
        var webs = new WrapPanel(); // sin logos: pedirlos aquí contactaría con webs que no se usan
        foreach (var (name, url) in WebLinks.Presets.Concat(L.Widgets.Where(w => w.Type == "web" && w.Enabled && WebLinks.IsWeb(w.Url) && WebLinks.Presets.All(p => p.Url != w.Url)).Select(w => (w.Group, w.Url))).ToList())
        {
            bool on = Cards.Shown(url); var b = Make.Button(name, () => { if (on) Cards.Remove(url); else Cards.Add(url, name); Refresh(); }, on ? "Primary" : "Soft"); b.Margin = new(0, 0, 8, 8); b.ToolTip = on ? "Quitar del escritorio" : "Poner en el escritorio"; webs.Children.Add(b);
        }
        var other = Make.Button("Otra web…", () => { if (Cards.Ask() is { } u) { Cards.Add(u, WebLinks.NameOf(u)); Refresh(); } }, "Soft", "\uE710"); other.Margin = new(0, 0, 8, 8); webs.Children.Add(other);
        var links = Make.Column(10, Make.Column(2, Make.Text("Webs", 13.5, bold: true), Make.Text("Tarjetas que abren una página en tu navegador con un clic. El logo se pide a la propia web. Si las prefieres juntas, activa el grupo Streaming.", 12, dim: true, wrap: true)), webs);
        var loose = new WrapPanel();
        foreach (var w in L.Widgets.Where(w => w.Type == "web" && w.Enabled && !WebLinks.IsWeb(w.Url)).ToList()) { var b = Make.Button(w.Group, () => { Cards.Remove(w.Url); Refresh(); }, "Primary"); b.Margin = new(0, 0, 8, 8); b.ToolTip = "Quitar del escritorio"; loose.Children.Add(b); }
        var pick = Make.Button("Elegir aplicaciones…", () => { var p = new AppPicker { Owner = this }; p.Closed += (_, _) => Refresh(); p.Show(); }, "Soft", "\uE710"); pick.Margin = new(0, 0, 8, 8); loose.Children.Add(pick);
        var apps = Make.Column(10, Make.Column(2, Make.Text("Aplicaciones sueltas", 13.5, bold: true), Make.Text("Una tarjeta para cada una, como las de las webs. También puedes ponerlas con clic derecho en el menú de NOVA o en un grupo.", 12, dim: true, wrap: true)), loose);
        var order = Make.Row(6, Make.Button("Derecha", () => WidgetLayout.Arrange(WidgetSide.Right)), Make.Button("Izquierda", () => WidgetLayout.Arrange(WidgetSide.Left)), Make.Button("Arriba", () => WidgetLayout.Arrange(WidgetSide.Top)));
        return Page("Widgets", "Se colocan solos en una cuadrícula, siempre alineados. Arrástralos para moverlos, y tira de su esquina inferior derecha (o Ctrl y la rueda) para cambiar el tamaño. El clic derecho tiene más opciones, como el estilo del reloj.", Make.Card(groups), Make.Card(apps), Make.Card(links), Make.Card(rows),
            Row("Ordenar todos", "Los pone seguidos, sin huecos.", order),
            Toggle("Bloquear posición y tamaño", "Evita moverlos sin querer.", S.LockWidgets, v => S.LockWidgets = v, false),
            TextRow("Ciudad para el tiempo", "Se envía a open-meteo.com para pedir la previsión. En blanco, no se consulta nada.", S.WeatherCity, "Por ejemplo, Madrid", v => S.WeatherCity = v),
            Range("Minutos de concentración (Pomodoro)", null, 5, 90, S.PomodoroMinutes, v => $"{v:0} min", v => S.PomodoroMinutes = (int)v, 5),
            Choice("Actualizar datos del sistema", "Sin widgets de sistema no se mide nada.", [("Cada segundo", 1), ("Cada 2 segundos", 2), ("Cada 5 segundos", 5), ("Cada 10 segundos", 10)], S.MonitorSeconds, v => S.MonitorSeconds = v, false));
    }

    UIElement SpacesPage()
    {
        var items = new List<UIElement> { Toggle("Barra de modos", "Arriba, en el centro del monitor principal. Al pasar el ratón enseña cada espacio en miniatura; las ventanas la tapan.", S.ModeBar, v => S.ModeBar = v) };
        foreach (var w in S.Workspaces.ToList())
        {
            bool on = w.Name == S.ActiveWorkspace; var apps = new TextBox { Text = string.Join(", ", w.TriggerApps), Tag = "Activar al abrir: steam, photoshop…", Margin = new(0, 10, 0, 0) }; AutomationProperties.SetName(apps, $"Aplicaciones que activan {w.Name}");
            apps.LostKeyboardFocus += (_, _) => { w.TriggerApps = Programs(apps.Text); Apply(false); };
            var name = Make.Row(10, new Border { Width = 14, Height = 14, CornerRadius = new(7), Background = new SolidColorBrush(Theme.Parse((on ? L : w.Look).Accent)) }, Make.Text(w.Name, 15, bold: true), Make.Text($"{w.Look.Theme} · {w.Look.Widgets.Count(x => x.Enabled) switch { 0 => "sin widgets", 1 => "1 widget", var n => n + " widgets" }}", 12, dim: true));
            var actions = Make.Row(4, on ? Make.Text("Activo", 12.5, dim: true) : Make.Button("Activar", () => { App.SwitchWorkspace(w.Name); Refresh(); }), Make.Icon("\uE8AC", $"Renombrar {w.Name}", () => { if (Dialogs.Prompt(this, "Renombrar", "Nombre del espacio:", w.Name) is { } n && S.Workspaces.All(x => x.Name != n)) { if (on) S.ActiveWorkspace = n; w.Name = n; Apply(false); Refresh(); } }, 13),
                on ? new Grid() : Make.Icon("\uE74D", $"Eliminar {w.Name}", () => { if (Dialogs.Confirm(this, "Eliminar espacio", $"Se eliminará «{w.Name}». Tus archivos y aplicaciones no se tocan.", "Eliminar")) { S.Workspaces.Remove(w); Apply(false); Refresh(); } }, 13));
            var card = Make.Column(0, Make.Sides(name, actions), apps);
            if (S.Windows.Profiles.Count > 0)
            {
                var names = S.Windows.Profiles.Select(p => p.Name).ToList(); var pick = new ComboBox { ItemsSource = names.Prepend("No mover las ventanas").ToList(), SelectedIndex = names.IndexOf(w.Windows) + 1 }; AutomationProperties.SetName(pick, $"Ventanas al activar {w.Name}");
                pick.SelectionChanged += (_, _) => { w.Windows = pick.SelectedIndex > 0 ? names[pick.SelectedIndex - 1] : ""; Apply(false); }; var row = Make.Sides(Make.Text("Ventanas al activarlo", 12.5, dim: true), pick); row.Margin = new(0, 10, 0, 0); card.Children.Add(row);
            }
            items.Add(Make.Card(card));
        }
        items.Add(Make.Button("Guardar el aspecto actual como espacio nuevo…", () =>
        {
            if (Dialogs.Prompt(this, "Espacio nuevo", "Ponle un nombre:", "Mi espacio") is not { } n) return;
            if (S.Workspaces.Any(w => w.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) { Dialogs.Error(this, "Ese nombre ya existe", "Elige otro nombre para el espacio."); return; }
            App.StoreActiveLook(); S.Workspaces.Add(new() { Name = n, Look = SettingsStore.Clone(L) }); S.ActiveWorkspace = n; Apply(false); Refresh();
        }, "Primary", "\uE710"));
        ((FrameworkElement)items[^1]).HorizontalAlignment = HorizontalAlignment.Left;
        return Page("Espacios de trabajo", "Cada espacio recuerda su tema, fondo, dock y widgets. Los cambios que hagas se guardan en el espacio activo.", [.. items]);
    }

    UIElement WindowsPage()
    {
        var w = S.Windows;
        return Page("Ventanas", "Reparte las ventanas en zonas. Windows sigue funcionando igual: NOVA solo mueve algo cuando se lo pides.",
            ActionRow("Diseños y perfiles", "El mapa de tus monitores, los diseños para repartir ventanas y los perfiles guardados.", "Abrir", () => Modules.Find("nova:windows")!.Open()),
            TextRow("Atajo para colocar la ventana en uso", "Enseña los diseños; pulsa una zona o su número. En blanco para desactivarlo.", w.Hotkey, "Win+Shift+Z", v => { w.Hotkey = v; App.RegisterHotkeys(this); }, 150),
            Toggle("Zonas al arrastrar con Mayús", "Mantén Mayús mientras mueves una ventana y suéltala en una zona.", w.DragZones, v => w.DragZones = v, false),
            Range("Separación entre ventanas", null, 0, 40, w.Gap, v => $"{v:0} px", v => w.Gap = (int)v, desktop: false),
            Toggle("Recordar dónde dejo cada aplicación", "Al volver a abrirla sale en el mismo sitio y con el mismo tamaño. Solo se guarda en este equipo.", w.Remember, v => { w.Remember = v; if (!v) w.Places.Clear(); Dispatcher.BeginInvoke(Refresh); }, false),
            w.Remember ? ActionRow("Olvidar los sitios", w.Places.Count == 1 ? "1 aplicación recordada." : $"{w.Places.Count} aplicaciones recordadas.", "Olvidar", () => { w.Places.Clear(); Apply(false); Refresh(); }) : new Grid(),
            TextRow("No mover nunca", "Programas que NOVA no debe colocar solo, separados por comas.", string.Join(", ", w.Ignored), "obs64, photoshop", v => w.Ignored = Programs(v)));
    }

    /// <summary>«steam, Photoshop.exe» → nombres de programa sin extensión.</summary>
    static List<string> Programs(string text) => [.. text.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a)];

    UIElement FilesPage() => Page("Explorador", "NOVA Files funciona junto al Explorador de Windows; no lo sustituye.",
        TextRow("Atajo para abrirlo", "En blanco para desactivarlo.", S.FilesHotkey, "Win+Shift+E", v => { S.FilesHotkey = v; App.RegisterHotkeys(this); }, 150),
        Toggle("Abrir comprimidos como carpetas", "ZIP, 7Z, RAR, TAR… con doble clic, sin extraer.", S.Files.OpenArchivesAsFolders, v => S.Files.OpenArchivesAsFolders = v, false),
        Toggle("Mostrar extensiones", null, S.Files.ShowExtensions, v => S.Files.ShowExtensions = v, false),
        Toggle("Mostrar archivos ocultos", null, S.Files.ShowHidden, v => S.Files.ShowHidden = v, false),
        Toggle("Recuperar las pestañas al abrir", null, S.Files.RestoreSession, v => S.Files.RestoreSession = v, false),
        Toggle("Recordar la vista y el orden de cada carpeta", "Lo que cambies en una carpeta se queda en ella. Al apagarlo se olvida lo guardado.", S.Files.RememberLooks, v => { S.Files.RememberLooks = v; if (!v) S.Files.Looks.Clear(); }, false),
        Toggle("Calcular el tamaño de las carpetas", "En las vistas de detalles y compacta. Lee el disco en segundo plano; en carpetas muy grandes tarda.", S.Files.FolderSizes, v => S.Files.FolderSizes = v, false),
        ActionRow("Borrar recientes y búsquedas", "Vacía la lista de la pantalla de inicio.", "Borrar", () => { S.Files.Recent.Clear(); S.Files.Searches.Clear(); Apply(false); }));

    UIElement QuickPage()
    {
        var q = S.Search;
        return Page("Buscador", "Un atajo y escribes lo que quieras abrir, buscar o calcular. Perdona erratas y aprende de lo que usas.",
            TextRow("Atajo del buscador", "Por ejemplo Alt+Space o Ctrl+Space.", S.Hotkey, "Alt+Space", v => { S.Hotkey = v; App.RegisterHotkeys(this); }, 150),
            Toggle("Enseñar lo reciente", "Al abrirlo, lo último que has abierto desde él. Los favoritos se marcan con Ctrl+D.", q.KeepRecent, v => { q.KeepRecent = v; if (!v) q.Recent.Clear(); }, false),
            Toggle("Ofrecer la búsqueda en la web", "NOVA no envía nada mientras escribes: solo se abre tu navegador si lo eliges.", q.Web, v => q.Web = v, false),
            Toggle("Incluir el portapapeles", "Mezcla el historial con los demás resultados. Apagado, sale solo en su categoría.", q.Clipboard, v => q.Clipboard = v, false),
            ActionRow("Olvidar lo aprendido", "NOVA ordena los resultados según lo que más usas. Solo se guarda en este equipo.", "Olvidar", () => { S.Usage.Clear(); q.Recent.Clear(); Apply(false); }),
            Make.Card(Make.Text("Tab cambia de categoría. También se eligen escribiendo una palabra y un espacio:\n\napp  aplicaciones\nfile  archivos\nfolder  carpetas\nsystem  NOVA y Windows\nclip  portapapeles\nweb  direcciones y búsquedas\ncalc  cálculos (15% de 200, sqrt(2)…)", 13, dim: true, wrap: true)));
    }

    internal static string Hours(int hours) => hours switch { < 1 => "nunca", 1 => "1 hora", < 24 => $"{hours} horas", 24 => "1 día", _ => $"{hours / 24} días" };

    UIElement ClipsPage()
    {
        var c = S.Clips; const string about = "Lo que copias, a mano para volver a usarlo. Nunca sale de este equipo: tú decides qué se guarda y cuánto tiempo.";
        var on = Toggle("Guardar lo que copio", "Apagarlo no borra lo que ya hay: eso se hace con «Vaciar» en su ventana, donde también puedes pausarlo un rato.", S.ClipboardHistory, v => { S.ClipboardHistory = v; Dispatcher.BeginInvoke(Refresh); }, false);
        if (!S.ClipboardHistory) return Page("Portapapeles", about, on);
        static UIElement Head(string text) { var t = Make.Text(text, 13, dim: true, bold: true); t.Margin = new(2, 12, 0, 8); return t; }
        return Page("Portapapeles", about, on,
            ActionRow("Abrir el historial", "Buscar, pegar, fijar y ordenar en categorías.", "Abrir", () => Modules.Find("nova:clipboard")!.Open()),
            TextRow("Atajo", "En blanco para desactivarlo. Windows+V sigue siendo el de Windows.", c.Hotkey, "Win+Alt+V", v => { c.Hotkey = v; App.RegisterHotkeys(this); }, 150), Head("Qué se guarda"),
            Toggle("Textos y enlaces", null, c.Texts, v => c.Texts = v, false), Toggle("Imágenes", "Las ocho últimas, además de las fijadas.", c.Images, v => c.Images = v, false), Toggle("Archivos", "Solo dónde están, no su contenido.", c.Files, v => c.Files = v, false),
            Toggle("Descartar datos delicados", "Números de tarjeta, cuentas bancarias y claves de servicios. Lo que copian los gestores de contraseñas no se guarda nunca.", c.SkipSensitive, v => c.SkipSensitive = v, false),
            TextRow("Programas que se ignoran", "Lo que copies en ellos no se guarda. Separados por comas.", string.Join(", ", c.Ignored), "keepass, bitwarden", v => c.Ignored = Programs(v)), Head("Cuánto tiempo"),
            Choice("Caduca lo que no fijes", null, [("Al cerrar NOVA o al llenarse", 0), ("En 1 hora", 1), ("En 8 horas", 8), ("En 1 día", 24), ("En 7 días", 168), ("En 30 días", 720)], c.Hours, v => c.Hours = v, false),
            Range("Cuántos se recuerdan", "Sin contar los fijados.", 20, 300, c.Max, v => $"{v:0}", v => c.Max = (int)v, 10, desktop: false),
            Choice("Conservar al cerrar NOVA", "Se guarda en tu carpeta de usuario, cifrado con tu cuenta de Windows.", [("Nada: solo en memoria", ClipSave.Nothing), ("Solo lo fijado y las categorías", ClipSave.Kept), ("Todo", ClipSave.All)], c.Save, v => { c.Save = v; if (v == ClipSave.Nothing) Clips.ClipboardHistory.Forget(); else Clips.ClipboardHistory.Touch(); }, false));
    }

    UIElement MediaPage()
    {
        var m = S.Media; (string, FolderKind)[] kinds = [("Lo que haya", FolderKind.Auto), ("Música", FolderKind.Music), ("Películas", FolderKind.Movies), ("Series", FolderKind.Series), ("Vídeos propios", FolderKind.Videos), ("Fotos", FolderKind.Photos)];
        var folders = m.Folders.ToList().Select(UIElement (f) =>
        {
            var kind = new ComboBox { ItemsSource = kinds.Select(k => k.Item1).ToList(), SelectedIndex = Array.FindIndex(kinds, k => k.Item2 == f.Kind), Width = 150 }; AutomationProperties.SetName(kind, $"Qué hay en {f.Path}"); kind.SelectionChanged += (_, _) => { f.Kind = kinds[kind.SelectedIndex].Item2; App.SaveSettings(); _ = Library.RefreshAsync(true, reread: true); };
            return Row(Path.GetFileName(f.Path.TrimEnd('\\')) is { Length: > 0 } n ? n : f.Path, f.Path + (Directory.Exists(f.Path) ? "" : "  ·  No está conectada"), Make.Row(6, kind, Make.Icon("\uE711", $"Quitar {f.Path}", () => { Library.RemoveFolder(f); Refresh(); }, 12)));
        });
        return Page("Multimedia", "Las carpetas en las que mira NOVA Multimedia. Solo las lee: no mueve, no renombra y no copia nada.",
            [ActionRow("Añadir una carpeta", "Cualquiera de este equipo, de un disco externo o de la red.", "Elegir…", () => { if (Dialogs.PickFolder("Añadir una carpeta a la biblioteca") is { } f) { Library.AddFolder(f, FolderKind.Auto); Refresh(); } }), .. folders,
            Toggle("Seguir los vídeos por donde los dejaste", null, m.Resume, v => m.Resume = v, false), Toggle("Mostrar subtítulos si los hay", "Los del vídeo o un archivo .srt con su mismo nombre.", m.Subtitles, v => m.Subtitles = v, false), Range("Tamaño de los subtítulos", null, 14, 60, m.SubtitleSize, v => $"{v:0} px", v => m.SubtitleSize = v, desktop: false),
            Range("Tiempo de cada foto en la presentación", null, 2, 30, m.SlideSeconds, v => $"{v:0} s", v => m.SlideSeconds = (int)v, desktop: false), Toggle("Recordar lo que reproduces", "Para «Seguir viendo» y «Reproducido hace poco». Se queda en este equipo.", m.Remember, v => m.Remember = v, false),
            ActionRow("Olvidar lo reproducido", "Los favoritos y las listas se quedan.", "Olvidar", () => _ = ForgetAsync())]);
        async Task ForgetAsync() { await Library.LoadAsync(); if (!Dialogs.Confirm(this, "¿Olvidar lo reproducido?", "Se borra por dónde ibas en cada vídeo y la lista de recientes. No se puede deshacer.", "Olvidar")) return; Library.State.Played.Clear(); Library.Touch(); }
    }

    UIElement CapturePage()
    {
        var c = S.Capture;
        return Page("Capturas", "Un trozo, una ventana o el monitor entero, y encima flechas, texto o lo que quieras tapar.",
            ActionRow("Capturar ahora", "Arrastra un trozo o pulsa una ventana. Con Intro, todo el monitor.", "Capturar", () => Capture.Start(CaptureFor.Image)),
            TextRow("Atajo", "En blanco para desactivarlo. Windows+Mayús+S sigue siendo el de Windows.", c.Hotkey, "Win+Alt+S", v => { c.Hotkey = v; App.RegisterHotkeys(this); }, 150),
            Toggle("Copiarla nada más hacerla", "Así ya se puede pegar aunque no toques nada más.", c.Copy, v => c.Copy = v, false),
            ActionRow("Carpeta donde se guardan", c.Folder.Length > 0 ? c.Folder : "«Capturas de NOVA», dentro de Imágenes.", "Cambiar", () => { if (Dialogs.PickFolder("Dónde guardar las capturas", c.Folder) is { } p) { c.Folder = p; App.SaveSettings(); Refresh(); } }));
    }

    UIElement NoticePage()
    {
        var n = S.Notices; const string about = "Los avisos de tus aplicaciones con el aspecto de NOVA. Windows sigue siendo quien los guarda; NOVA no hace copias.";
        var on = Toggle("Mostrar las notificaciones con NOVA", "Las alarmas, las llamadas y los avisos en los que se escribe la respuesta los sigue mostrando Windows.", n.Enabled, v => { n.Enabled = v; Dispatcher.BeginInvoke(Refresh); });
        var windows = ActionRow("Sonidos y permisos de cada aplicación", "El sonido lo pone Windows. Ahí también puedes impedir del todo que una aplicación avise.", "Abrir en Windows", () => Launch.Open("ms-settings:notifications"));
        if (!n.Enabled) return Page("Notificaciones", about, on, windows);
        (string, NoticeMode)[] modes = [("Mostrar", NoticeMode.Show), ("Ocultar el contenido", NoticeMode.Private), ("Solo en el historial", NoticeMode.HistoryOnly)];
        static UIElement Head(string text) { var t = Make.Text(text, 13, dim: true, bold: true); t.Margin = new(2, 12, 0, 8); return t; }
        return Page("Notificaciones", about, [on,
            ActionRow("Ver cómo quedan", $"El historial se abre con {(S.WinKeyMenu ? "Windows+N, " : "")}la campana del dock o el botón Avisos del centro de control.", "Enviar una de prueba", () => Notices.Own("Así se ven tus notificaciones", "Pasa el ratón por encima para que no se vaya. Clic derecho para más opciones.", null)),
            Choice("Dónde salen", "En el monitor principal.", [("Arriba a la derecha", NoticeCorner.TopRight), ("Arriba a la izquierda", NoticeCorner.TopLeft), ("Abajo a la derecha", NoticeCorner.BottomRight), ("Abajo a la izquierda", NoticeCorner.BottomLeft)], n.Corner, v => { n.Corner = v; NoticeWindow.CloseAll(); }, false),
            Choice("Cuánto duran", "Pasado el tiempo de Windows, pulsarlas abre la aplicación en vez del mensaje exacto.", [("4 segundos", 4), ("6 segundos", 6), ("10 segundos", 10), ("20 segundos", 20), ("Hasta que las cierre", 0)], n.Seconds, v => n.Seconds = v, false),
            Toggle("Ocultar el contenido de todas", "Solo dice qué aplicación avisa.", n.HideText, v => n.HideText = v, false),
            Toggle("Campana en el dock", "Dice cuántas hay sin ver.", n.Bell, v => n.Bell = v),
            Head("No molestar"),
            Toggle("No molestar", "Llegan al historial sin salir en pantalla.", n.Quiet, v => n.Quiet = v, false),
            Toggle("No interrumpir a pantalla completa", "Mientras juegas o ves un vídeo, van directos al historial.", n.QuietFullscreen, v => n.QuietFullscreen = v, false),
            Toggle("Horas tranquilas", "Lo mismo, cada día a las horas que elijas.", n.QuietHours, v => { n.QuietHours = v; Dispatcher.BeginInvoke(Refresh); }, false),
            n.QuietHours ? Range("Desde", null, 0, 23, n.QuietFrom, v => $"{v:0}:00", v => n.QuietFrom = (int)v, desktop: false) : new Grid(),
            n.QuietHours ? Range("Hasta", null, 0, 23, n.QuietTo, v => $"{v:0}:00", v => n.QuietTo = (int)v, desktop: false) : new Grid(),
            Head("Por aplicación"),
            .. n.Apps.Count == 0 ? [Make.Text("Aquí aparecerán las aplicaciones según vayan avisando.", 13, dim: true)] : n.Apps.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => (UIElement)Choice(a.Name, null, modes, a.Mode, v => a.Mode = v, false)),
            Head("Windows"), windows]);
    }

    UIElement AutoPage()
    {
        var rules = new StackPanel();
        foreach (var r in S.Rules.ToList())
        {
            var ext = new TextBox { Text = r.Extensions, Tag = "pdf, docx", Width = 150 }; AutomationProperties.SetName(ext, "Extensiones"); ext.LostKeyboardFocus += (_, _) => { r.Extensions = ext.Text; Apply(false); };
            var dest = Make.Button(r.Destination.Length > 0 ? r.Destination : "Elegir carpeta…", () => { if (Dialogs.PickFolder("Mover a…", r.Destination) is { } p) { r.Destination = p; Apply(false); Refresh(); } });
            var row = Make.Sides(Make.Row(10, ext, Make.Glyph("\uE72A", 12, "Dim"), dest), Make.Icon("\uE711", "Quitar regla", () => { S.Rules.Remove(r); Apply(false); Refresh(); }, 11)); row.Margin = new(0, 4, 0, 4); rules.Children.Add(row);
        }
        if (S.Rules.Count == 0) rules.Children.Add(Make.Text("Sin reglas todavía. Ejemplo: pdf → Documentos\\PDF", 13, dim: true));
        var add = Make.Button("Añadir regla", () => { S.Rules.Add(new()); Apply(false); Refresh(); }, "Soft", "\uE710"); add.HorizontalAlignment = HorizontalAlignment.Left;
        return Page("Automatizar", "Reglas sencillas que trabajan por ti. Nunca borran nada y se pueden deshacer.", Make.Card(rules), add,
            Toggle("Aplicar las reglas a Descargas en cuanto termine cada descarga", "Solo mueve los tipos que tengan regla.", S.AutoOrganizeDownloads, v => { S.AutoOrganizeDownloads = v; App.WatchDownloads(); }, false),
            Row("Cambiar de espacio al abrir una aplicación", "Se configura en cada espacio; al cerrarla vuelve el anterior.", Make.Button("Ir a Espacios", () => Open("Espacios"))));
    }

    UIElement UpdatePage()
    {
        var state = Make.Text(Updates.Available is { } a ? $"Versión {a} disponible" : "Pulsa para buscar una versión nueva.", 14, bold: true, wrap: true); var notes = Make.Text(Updates.Notes, 13, dim: true, wrap: true); var bar = new ProgressBar { Visibility = Visibility.Collapsed, Margin = new(0, 12, 0, 0) };
        Button go = null!;
        go = Make.Button(Updates.Available is null ? "Buscar actualización" : "Actualizar ahora", async () =>
        {
            go.IsEnabled = false;
            try
            {
                if (Updates.Available is null)
                {
                    if (!Updates.CanUpdate) { state.Text = "Esta copia no se instaló con el instalador, así que no puede actualizarse sola."; return; }
                    state.Text = "Buscando…"; var v = await Updates.CheckAsync();
                    if (v is null) { state.Text = "Ya tienes la última versión."; return; }
                    Refresh(); return;
                }
                bar.Visibility = Visibility.Visible; await Updates.InstallAsync(p => Dispatcher.BeginInvoke(() => { bar.Value = p; state.Text = p < 100 ? $"Descargando… {p} %" : "Instalando y reiniciando…"; }));
            }
            catch (Velopack.Exceptions.ChecksumFailedException ex) { Log.Error("Actualización", ex); state.Text = "La descarga llegó dañada o alterada y se ha descartado. Tu versión actual sigue intacta; vuelve a intentarlo."; }
            catch (Exception ex) { Log.Error("Actualización", ex); state.Text = "No se ha podido actualizar. Tu versión actual sigue intacta. " + ex.Message; }
            finally { go.IsEnabled = true; }
        }, "Primary", "\uE895");
        go.HorizontalAlignment = HorizontalAlignment.Left; go.Margin = new(0, 16, 0, 0); notes.Margin = new(0, 8, 0, 0);
        return Page("Actualizar", $"NOVA Desktop {Updates.CurrentVersion}", Make.Card(Make.Column(0, state, notes, bar, go), new(20)),
            Toggle("Avisarme cuando haya una versión nueva", "Consulta GitHub al arrancar y una vez al día.", S.CheckUpdates, v => S.CheckUpdates = v, false),
            ActionRow("Registros", "Útiles si algo falla.", "Abrir carpeta", () => { System.IO.Directory.CreateDirectory(Log.Folder); App.OpenFiles(Log.Folder); }));
    }
}
