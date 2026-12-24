using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Nova.App.Desktop;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Quick;

namespace Nova.App.Quick;

/// <summary>Lanzador: aplicaciones, archivos, cálculos, web, portapapeles y acciones de NOVA y de Windows. Con la tecla Windows es también el menú de inicio.</summary>
public sealed class QuickWindow : Window
{
    sealed record Result(string Title, string Subtitle, string Glyph, int Score, Action Run, string? Key = null, string? IconPath = null, string? FilePath = null, Clip? Clip = null);

    readonly TextBox box = new() { FontSize = 20, Background = Brushes.Transparent, BorderThickness = new(0), Padding = new(0), Tag = "Busca aplicaciones, archivos, o escribe un cálculo…" };
    readonly ListBox list = new() { MaxHeight = 440, Margin = new(8, 0, 8, 8), Focusable = false };
    readonly TextBlock hint = Make.Text("", 11.5, dim: true);
    readonly Border line = new() { Height = 1 };
    List<Result> results = [];
    int version;
    readonly StartHome home; readonly Grid body = new();
    /// <summary>Abierto como menú de inicio (abajo, con portada) en vez de como lanzador.</summary>
    public bool IsMenu { get; private set; }

    public QuickWindow()
    {
        Title = "NOVA Quick"; Width = 720; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual; FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        AutomationProperties.SetName(box, "Buscar");
        var icon = Make.Glyph("\uE721", 18, "Accent"); icon.Margin = new(0, 0, 14, 0); DockPanel.SetDock(icon, Dock.Left);
        var top = new DockPanel { Margin = new(22, 18, 22, 18), Children = { icon, box } };
        line.Res(Border.BackgroundProperty, "Line"); line.Margin = new(0, 0, 0, 8);
        hint.Margin = new(22, 0, 22, 12); hint.Text = "Intro abrir   ·   Ctrl+Intro ver carpeta   ·   app  file  folder  web  calc  system  clip";
        home = new(Hide); body.Children.Add(list); body.Children.Add(home);
        var plate = new Border { Margin = new(24), BorderThickness = new(1), CornerRadius = new(18), Child = Make.Column(0, top, line, body, hint), Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.45 } }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line");
        Content = plate;
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW);
        box.TextChanged += (_, _) => _ = UpdateAsync();
        Deactivated += (_, _) => Hide();
        PreviewKeyDown += OnKey;
        bool ready = Index.Apps.Count > 0; Index.AppsRead += () => { if (!ready && IsVisible && IsMenu) home.Refresh(); ready = true; };
        // Escribir con el foco en un icono de la portada busca igualmente.
        PreviewTextInput += (_, e) => { if (box.IsKeyboardFocused || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return; box.Focus(); box.AppendText(e.Text); box.CaretIndex = box.Text.Length; e.Handled = true; };
        list.ContextMenu = new();
        list.ContextMenuOpening += (_, e) => { e.Handled = true; if (list.SelectedIndex >= 0 && results[list.SelectedIndex] is { IconPath: { } p, FilePath: null } r) StartHome.Menu(p, r.Title, Hide, null).IsOpen = true; };
        list.PreviewMouseLeftButtonUp += (_, e) => { if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is not null) Run(false); }; // no al soltar la barra de desplazamiento
    }

    public void Toggle(string text = "", bool menu = false)
    {
        if (IsVisible) { Hide(); return; }
        IsMenu = menu; hint.Visibility = menu ? Visibility.Collapsed : Visibility.Visible;
        _ = Index.RefreshAsync(); if (menu) home.Refresh();
        box.Text = text; box.CaretIndex = text.Length;
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var h = new WindowInteropHelper(this).EnsureHandle(); Native.Cloak(h, true); Show();
        Native.MoveToMonitor(h, screen); double tall = Math.Clamp(screen.Height / VisualTreeHelper.GetDpi(this).DpiScaleX - 220, 320, 650);
        body.Height = menu ? tall : double.NaN; list.MaxHeight = menu ? tall : 440;
        ShowBody(); UpdateLayout(); double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double space = App.Settings.Look.Dock is { Enabled: true, Edge: DockEdge.Bottom } d ? d.IconSize + 34 + d.Margin : 12;
        int top = menu ? Math.Max(screen.Top, screen.Bottom - (int)((ActualHeight - 24 + space) * dpi)) : screen.Top + screen.Height / 6;
        Native.SetWindowPos(h, 0, screen.Left + (int)((screen.Width - Width * dpi) / 2), top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER);
        Reveal.Open(this, (FrameworkElement)Content, menu ? 26 : -14);
        WinKey.BringToFront(h); box.Focus();
        _ = UpdateAsync();
    }

    void ShowBody()
    {
        bool front = IsMenu && box.Text.Trim().Length == 0;
        home.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        list.Visibility = !front && results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        line.Visibility = front || results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Resultados ----------

    async Task UpdateAsync()
    {
        int mine = ++version; var text = box.Text.Trim();
        if (IsMenu && text.Length == 0) { results = []; list.Items.Clear(); ShowBody(); return; } // se ve la portada, no la lista
        var usage = App.Settings.Usage; var clips = ClipboardHistory.Items.ToList(); var copy = new Dictionary<string, int>(usage);
        var found = await Task.Run(() => Search(text, copy, clips));
        if (mine != version) return; // ya se ha escrito otra letra
        results = found; list.Items.Clear();
        foreach (var r in results) { var item = new ListBoxItem { Content = Row(r) }; AutomationProperties.SetName(item, $"{r.Title}, {r.Subtitle}"); list.Items.Add(item); }
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        ShowBody();
    }

    static readonly string[] Modes = ["app", "file", "folder", "web", "calc", "system", "clip"];

    static List<Result> Search(string text, Dictionary<string, int> usage, List<Clip> clips)
    {
        string mode = "", q = text; int space = text.IndexOf(' ');
        if (space > 0 && Modes.Contains(text[..space].ToLowerInvariant())) { mode = text[..space].ToLowerInvariant(); q = text[(space + 1)..].Trim(); } else if (text.ToLowerInvariant() is "clip" or "system") { mode = text.ToLowerInvariant(); q = ""; }
        var f = Fuzzy.Fold(q); var all = new List<Result>();
        bool In(string m) => mode.Length == 0 || mode == m;
        int Boost(string? key) => key is not null && usage.TryGetValue(key, out var n) ? Math.Min(250, 40 + n * 12) : 0;

        if (In("calc") && Calculator.TryEvaluate(q, out var value) && (mode == "calc" || q.AsSpan().IndexOfAny("+-*/^%(×÷") >= 0))
        { var s = value.ToString("#,0.##########", System.Globalization.CultureInfo.CurrentCulture); all.Add(new(s, "Intro copia el resultado", "\uE8EF", 5000, () => ClipboardHistory.Put(new(value.ToString("0.##########", System.Globalization.CultureInfo.CurrentCulture), null, null, DateTime.Now)))); }
        if (mode == "clip")
            all.AddRange(clips.Where(c => q.Length == 0 || c.Text.Contains(q, StringComparison.OrdinalIgnoreCase)).OrderByDescending(c => c.Pinned).Take(40).Select((c, i) => new Result(c.Text.Length > 160 ? c.Text[..160] : c.Text, (c.Pinned ? "Fijado · " : "") + $"{c.When:HH:mm} · Intro pega · Ctrl+S fija · Supr borra", c.Image is not null ? "\uEB9F" : c.Files is not null ? "\uE8B7" : "\uE8C8", 4000 - i, () => Paste(c), Clip: c)));
        if (In("app"))
            foreach (var a in Index.Apps) { int s = Fuzzy.Score(a.Folded, f); if (q.Length == 0) s = Boost(a.Path) > 0 ? 1 : 0; if (s > 0) all.Add(new(a.Name, "Aplicación", "\uE7C3", s + 60 + Boost(a.Path), () => Launch.Open(a.Path), a.Path, IconPath: a.Path)); }
        if (In("system")) foreach (var (name, sub, glyph, words, run) in Commands()) { int s = q.Length == 0 ? mode == "system" ? 1 : 0 : Math.Max(Fuzzy.Score(Fuzzy.Fold(name), f), Fuzzy.Score(words, f) - 60); if (s > 0) all.Add(new(name, sub, glyph, s + Boost("cmd:" + name), run, "cmd:" + name)); }
        if ((In("file") || mode == "folder") && f.Length >= 2)
        {
            var files = new List<Result>();
            foreach (var e in Index.Files)
            {
                if (mode == "folder" && !e.IsFolder || mode == "file" && e.IsFolder) continue;
                int s = Fuzzy.Score(e.Folded, f); if (s < 200) continue;
                var path = Path.Combine(e.Folder, e.Name);
                files.Add(new(e.Name, e.Folder, e.IsFolder ? "\uE8B7" : "\uE8A5", s - 90 + Boost(path), () => { if (e.IsFolder) App.OpenFiles(path); else { App.RememberRecent(path); Launch.Open(path); } }, path, IconPath: e.IsFolder ? null : path, FilePath: path));
            }
            all.AddRange(files.OrderByDescending(r => r.Score).Take(mode.Length == 0 ? 12 : 40));
        }
        if (q.Length > 0 && In("web"))
        {
            bool url = Uri.TryCreate(q.Contains("://") ? q : "https://" + q, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u!.Host.Contains('.') && !q.Contains(' ') && u.Host.Split('.')[^1].Length >= 2 && u.Host.Split('.')[^1].All(char.IsLetter);
            if (url) all.Add(new($"Abrir {u!.Host}", u.AbsoluteUri, "\uE774", mode == "web" ? 3000 : 420, () => Launch.Open(u.AbsoluteUri)));
            all.Add(new($"Buscar «{q}» en la web", "Se abre en tu navegador", "\uE721", 5, () => Launch.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(q))));
        }
        return [.. all.OrderByDescending(r => r.Score).Take(mode is "clip" or "file" or "folder" ? 40 : 14)];
    }

    static IEnumerable<(string Name, string Sub, string Glyph, string Words, Action Run)> Commands()
    {
        void Ui(Action a) => Application.Current.Dispatcher.BeginInvoke(a);
        foreach (var m in Modules.All) yield return (m.Name, m.About, m.Glyph, m.Words, () => Ui(m.Open));
        foreach (var l in App.Settings.Windows.All) yield return ($"Repartir ventanas: {l.Name}", "En el monitor del ratón", "\uE737", "diseno layout " + Fuzzy.Fold(l.Name), () => Ui(() => { var c = System.Windows.Forms.Cursor.Position; _ = Nova.App.Arrange.WindowManager.ArrangeAsync(Displays.At(c), l); }));
        foreach (var p in App.Settings.Windows.Profiles) yield return ($"Colocar ventanas: {p.Name}", "Perfil de NOVA Ventanas", "\uE737", "perfil " + Fuzzy.Fold(p.Name), () => Ui(() => _ = Nova.App.Arrange.WindowManager.Apply(p)));
        yield return ("Dejar las ventanas como estaban", "Deshace la última colocación", "\uE7A7", "deshacer ventanas undo", () => Ui(() => _ = Nova.App.Arrange.WindowManager.UndoAsync()));
        yield return ("Ordenar el escritorio", "Agrupa los archivos sueltos en carpetas", "\uE8CB", "organizar limpiar desktop", () => new Tools.OrganizeWindow(null, KnownFolders.All[0].Path).ShowDialog());
        yield return ("Ordenar Descargas", "Agrupa los archivos sueltos en carpetas", "\uE896", "organizar limpiar downloads", () => new Tools.OrganizeWindow(null, KnownFolders.Downloads).ShowDialog());
        yield return ("Mostrar u ocultar iconos del escritorio", "NOVA", "\uE7F4", "iconos escritorio", () => { App.Settings.Look.HideDesktopIcons = !DesktopShell.IconsHidden; App.SaveSettings(); App.ApplyDesktop(); });
        yield return ("Siguiente fondo", "Cambia el fondo de pantalla", "\uEB9F", "wallpaper fondo", () => Wallpapers.Next());
        yield return ("Historial del portapapeles", "Lo último que has copiado", "\uE8C8", "clipboard copiar", () => Ui(() => App.ToggleQuick("clip ")));
        foreach (var w in App.Settings.Workspaces) yield return ($"Espacio {w.Name}", "Cambiar de espacio de trabajo", "\uE821", "perfil workspace " + Fuzzy.Fold(w.Name), () => App.SwitchWorkspace(w.Name));
        foreach (var p in Power.All) yield return (p.Name, "Windows", p.Glyph, p.Words, p.Run);
        yield return ("Centro de control", "Audio, Bluetooth, brillo y segundo plano", "\uE9E9", "volumen brillo bandeja iconos", () => Ui(App.ToggleCenter));
        yield return ("Mostrar la barra de Windows un momento", "Vuelve a ocultarse a los 20 segundos", "\uE75B", "taskbar barra de tareas bandeja", Taskbar.Peek);
        yield return ("Administrador de tareas", "Windows", "\uE9D9", "task manager procesos", () => Launch.Open("taskmgr.exe"));
        yield return ("Configuración de Windows", "Windows", "\uE713", "settings ajustes", () => Launch.Open("ms-settings:"));
        yield return ("Pantalla", "Configuración de Windows", "\uE7F4", "monitor resolucion display", () => Launch.Open("ms-settings:display"));
        yield return ("Sonido", "Configuración de Windows", "\uE767", "audio volumen", () => Launch.Open("ms-settings:sound"));
        yield return ("Bluetooth", "Configuración de Windows", "\uE702", "dispositivos", () => Launch.Open("ms-settings:bluetooth"));
        yield return ("Red e Internet", "Configuración de Windows", "\uE968", "wifi network", () => Launch.Open("ms-settings:network"));
        yield return ("Aplicaciones instaladas", "Configuración de Windows", "\uE71D", "desinstalar programas", () => Launch.Open("ms-settings:appsfeatures"));
        yield return ("Windows Update", "Configuración de Windows", "\uE895", "actualizar", () => Launch.Open("ms-settings:windowsupdate"));
        yield return ("Panel de control", "Windows", "\uE770", "control panel", () => Launch.Open("control.exe"));
        yield return ("Terminal", "En tu carpeta de usuario", "\uE756", "cmd powershell consola", () => Launch.Terminal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        yield return ("Papelera de reciclaje", "Ver, restaurar o vaciar", "\uE74D", "recycle bin borrados", () => App.OpenFiles(FilePane.BinPath));
    }

    static UIElement Row(Result r)
    {
        FrameworkElement icon;
        if (r.IconPath is not null) { var i = new Image { Width = 28, Height = 28 }; _ = Load(i, r.IconPath); icon = i; } else { icon = Make.Glyph(r.Glyph, 17, "Accent"); icon.Width = 28; }
        icon.Margin = new(6, 2, 14, 2); DockPanel.SetDock(icon, Dock.Left);
        var title = Make.Text(r.Title.ReplaceLineEndings(" "), 14); var sub = Make.Text(r.Subtitle, 11.5, dim: true); sub.Margin = new(0, 1, 0, 0);
        return new DockPanel { Children = { icon, new StackPanel { Children = { title, sub }, VerticalAlignment = VerticalAlignment.Center } } };
        static async Task Load(Image i, string p) => i.Source = await Icons.LoadAsync(p, 64);
    }

    // ---------- Acciones ----------

    static void Paste(Clip c)
    {
        ClipboardHistory.Put(c);
        // La ventana anterior recupera el foco al ocultarse el lanzador; entonces se envía Ctrl+V.
        _ = Task.Delay(120).ContinueWith(_ => Native.Press(0x11, 0x56));
    }

    void Run(bool reveal)
    {
        if (list.SelectedIndex < 0 || list.SelectedIndex >= results.Count) return;
        var r = results[list.SelectedIndex];
        Hide();
        if (r.Key is not null) { App.Settings.Usage[r.Key] = App.Settings.Usage.GetValueOrDefault(r.Key) + 1; App.SaveSettings(); }
        if (reveal && r.FilePath is not null) App.OpenFiles(r.FilePath); else r.Run();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control; var clip = list.SelectedIndex >= 0 && list.SelectedIndex < results.Count ? results[list.SelectedIndex].Clip : null;
        if (home.IsVisible)
        {
            if (e.Key is Key.Escape) Hide(); else if (e.Key is Key.Down && box.IsKeyboardFocused) home.FocusFirst(); else return;
            e.Handled = true; return;
        }
        switch (e.Key)
        {
            case Key.Escape: if (box.Text.Length > 0) box.Clear(); else Hide(); break;
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.Enter: Run(ctrl); break;
            case Key.S when ctrl && clip is not null: clip.Pinned ^= true; _ = UpdateAsync(); break;
            case Key.Delete when clip is not null && box.CaretIndex == box.Text.Length: ClipboardHistory.Items.Remove(clip); _ = UpdateAsync(); break;
            default: return;
        }
        e.Handled = true;
    }
    void Move(int step) { if (list.Items.Count == 0) return; list.SelectedIndex = (list.SelectedIndex + step + list.Items.Count) % list.Items.Count; list.ScrollIntoView(list.SelectedItem); }
}

