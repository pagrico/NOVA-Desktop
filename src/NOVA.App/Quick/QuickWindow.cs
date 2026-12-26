using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Nova.App.Clips;
using Nova.App.Desktop;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Quick;

namespace Nova.App.Quick;

/// <summary>Buscador: enseña lo que encuentra <see cref="Finder"/>. Con la tecla Windows es también el menú de inicio.</summary>
public sealed class QuickWindow : Window
{
    readonly TextBox box = new() { FontSize = 20, Background = Brushes.Transparent, BorderThickness = new(0), Padding = new(0), Tag = "Busca aplicaciones, archivos, o escribe un cálculo…" };
    readonly ListBox list = new() { MaxHeight = 440, Margin = new(8, 0, 8, 8), Focusable = false };
    readonly TextBlock hint = Make.Text("", 11.5, dim: true);
    readonly Border line = new() { Height = 1 };
    readonly StackPanel chips = new() { Orientation = Orientation.Horizontal, Margin = new(16, 0, 16, 10) };
    string mode = ""; int version;
    Result? Current => (list.SelectedItem as ListBoxItem)?.Tag as Result;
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
        hint.Margin = new(22, 0, 22, 12); hint.Text = "Intro abrir   ·   Ctrl+Intro ver carpeta   ·   Ctrl+K más acciones   ·   Tab cambia de categoría";
        home = new(Hide); body.Children.Add(list); body.Children.Add(home);
        var plate = new Border { Margin = new(24), BorderThickness = new(1), CornerRadius = new(18), Child = Make.Column(0, top, chips, line, body, hint), Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.45 } }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line");
        Content = plate;
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW);
        box.TextChanged += (_, _) => _ = UpdateAsync();
        Native.NoUserClose(this, Hide); Deactivated += (_, _) => Hide();
        PreviewKeyDown += OnKey;
        bool ready = Index.Apps.Count > 0; Index.AppsRead += () => { if (!ready && IsVisible && IsMenu) home.Refresh(); ready = true; };
        // Escribir con el foco en un icono de la portada busca igualmente.
        PreviewTextInput += (_, e) => { if (box.IsKeyboardFocused || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return; box.Focus(); box.AppendText(e.Text); box.CaretIndex = box.Text.Length; e.Handled = true; };
        list.ContextMenu = new();
        list.ContextMenuOpening += (_, e) => { e.Handled = true; if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem { Tag: Result } i) { list.SelectedItem = i; Actions(null); } };
        list.PreviewMouseLeftButtonUp += (_, e) => { if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem { Tag: Result }) Run(false); }; // no al soltar la barra de desplazamiento
    }

    public void Toggle(string text = "", bool menu = false)
    {
        if (IsVisible) { Hide(); return; }
        IsMenu = menu; hint.Visibility = menu ? Visibility.Collapsed : Visibility.Visible;
        _ = Index.RefreshAsync(); Media.Library.Warm(); if (menu) home.Refresh();
        mode = ""; box.Text = text; box.CaretIndex = text.Length; DrawChips();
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
        chips.Visibility = front ? Visibility.Collapsed : Visibility.Visible;
        list.Visibility = !front && list.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        line.Visibility = front || list.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Resultados ----------

    void DrawChips()
    {
        chips.Children.Clear();
        foreach (var (m, name) in Finder.Modes)
        {
            var b = Make.Button(name, () => { SetMode(m); box.Focus(); }, m == mode ? "Soft" : ""); b.Padding = new(9, 4, 9, 5); b.FontSize = 12; b.IsTabStop = false; b.Focusable = false; b.Res(ForegroundProperty, m == mode ? "Text" : "Dim"); chips.Children.Add(b);
        }
    }
    void SetMode(string m) { mode = m; DrawChips(); _ = UpdateAsync(); }

    async Task UpdateAsync()
    {
        // «file informe» elige la categoría sin tocar el ratón.
        int space = box.Text.IndexOf(' '); if (mode.Length == 0 && space > 0 && Finder.Modes.Any(m => m.Mode == box.Text[..space].ToLowerInvariant())) { var rest = box.Text[(space + 1)..]; mode = box.Text[..space].ToLowerInvariant(); DrawChips(); box.Text = rest; box.CaretIndex = rest.Length; return; }
        int mine = ++version; var text = box.Text.Trim(); var m = mode;
        if (IsMenu && text.Length == 0 && m.Length == 0) { list.Items.Clear(); ShowBody(); return; } // se ve la portada, no la lista
        var now = Finder.Now(); var found = await Task.Run(() => Finder.Search(text, m, now));
        if (mine != version) return; // ya se ha escrito otra letra
        list.Items.Clear(); Kind? last = null;
        foreach (var r in found)
        {
            if (r.Kind != last) { last = r.Kind; var t = Make.Text(Finder.Title(r.Kind), 11.5, dim: true, bold: true); t.Margin = new(6, list.Items.Count == 0 ? 0 : 6, 0, 0); list.Items.Add(new ListBoxItem { Content = t, IsEnabled = false, Focusable = false }); }
            var item = new ListBoxItem { Content = Row(r), Tag = r }; AutomationProperties.SetName(item, $"{r.Title}, {r.Subtitle}"); list.Items.Add(item);
        }
        if (found.Count > 0) { list.SelectedIndex = 1; list.ScrollIntoView(list.Items[0]); }
        else if (text.Length > 0 || m.Length > 0) list.Items.Add(new ListBoxItem { IsEnabled = false, Content = Make.Text(m == "clip" && !App.Settings.ClipboardHistory ? "El historial del portapapeles está apagado. Se enciende en Ajustes." : text.Length == 0 ? "Escribe para buscar." : $"Nada coincide con «{text}».", 13, dim: true) });
        ShowBody();
    }

    static UIElement Row(Result r)
    {
        FrameworkElement icon;
        if (r.IconPath is not null) { var i = new Image { Width = 28, Height = 28 }; _ = Load(i, r.IconPath); icon = i; } else { icon = Make.Glyph(r.Glyph, 17, "Accent"); icon.Width = 28; }
        icon.Margin = new(6, 2, 14, 2); DockPanel.SetDock(icon, Dock.Left);
        var title = Make.Text(r.Title.ReplaceLineEndings(" "), 14); var sub = Make.Text(r.Subtitle, 11.5, dim: true); sub.Margin = new(0, 1, 0, 0);
        var row = new DockPanel { Children = { icon } };
        if (r.Key is not null && r.Kind != Kind.Favorite && App.Settings.Search.Favorites.Contains(r.Key) || r.Clip is { Pinned: true }) { var star = Make.Glyph(r.Clip is null ? "\uE735" : "\uE840", 12, "Dim"); star.Margin = new(8, 0, 6, 0); DockPanel.SetDock(star, Dock.Right); row.Children.Add(star); }
        row.Children.Add(new StackPanel { Children = { title, sub }, VerticalAlignment = VerticalAlignment.Center }); return row;
        static async Task Load(Image i, string p) => i.Source = await Icons.LoadAsync(p, 64);
    }

    // ---------- Acciones ----------

    void Run(bool reveal)
    {
        if (Current is not { } r) return;
        Hide(); Remember(r);
        if (reveal && r.FilePath is not null) App.OpenFiles(r.FilePath); else r.Run();
    }

    static void Remember(Result r)
    {
        if (r.Key is null) return;
        App.Settings.Usage[r.Key] = App.Settings.Usage.GetValueOrDefault(r.Key) + 1;
        if (App.Settings.Search.KeepRecent) { var l = App.Settings.Search.Recent; l.Remove(r.Key); l.Insert(0, r.Key); if (l.Count > 20) l.RemoveRange(20, l.Count - 20); }
        App.SaveSettings();
    }

    /// <summary>Todo lo que se puede hacer con el resultado elegido.</summary>
    /// <param name="at">Junto a qué se abre; null: junto al ratón.</param>
    void Actions(UIElement? at)
    {
        if (Current is not { } r) return;
        MenuItem Do(string text, string glyph, Action run, string gesture = "") => Make.Item(text, () => { Hide(); run(); }, glyph, gesture);
        var s = App.Settings.Search; bool favorite = r.Key is not null && s.Favorites.Contains(r.Key);
        var star = r.Key is null ? null : Make.Item(favorite ? "Quitar de favoritos" : "Añadir a favoritos", () => { if (!s.Favorites.Remove(r.Key)) s.Favorites.Add(r.Key); App.SaveSettings(); _ = UpdateAsync(); }, favorite ? "\uE8D9" : "\uE734", "Ctrl+D");
        var forget = r.Kind is Kind.Recent or Kind.Usual ? Make.Item("Quitar de esta lista", () => { s.Recent.Remove(r.Key!); App.Settings.Usage.Remove(r.Key!); App.SaveSettings(); _ = UpdateAsync(); }, "\uE711") : null;
        bool folder = r.FilePath is not null && r.IconPath is null; ContextMenu menu;
        if (r.Clip is { } c) menu = Make.Menu(Do("Pegar", "\uE77F", r.Run, "Intro"), Do("Copiar", "\uE8C8", () => ClipboardHistory.Put(c)), new Separator(), Make.Item(c.Pinned ? "Dejar de fijar" : "Fijar", () => { c.Pinned ^= true; ClipboardHistory.Touch(); _ = UpdateAsync(); }, "\uE718", "Ctrl+S"), Make.Item("Borrar", () => { ClipboardHistory.Remove(c); _ = UpdateAsync(); }, "\uE74D", "Supr"));
        else if (r.FilePath is { } p) menu = Make.Menu(Do("Abrir", folder ? "\uE838" : "\uE8E5", () => { Remember(r); r.Run(); }, "Intro"), folder ? null : Do("Abrir con…", "\uE7AC", () => Launch.OpenWith(p)), Do("Mostrar en su carpeta", "\uE8DA", () => App.OpenFiles(Path.GetDirectoryName(p) is { } parent && folder ? parent : p), folder ? "" : "Ctrl+Intro"), new Separator(),
            Do("Copiar", "\uE8C8", () => ClipboardHistory.CopyFiles(p)), Do("Copiar la ruta", "\uE8EF", () => ClipboardHistory.Copy(p), "Ctrl+Mayús+C"), folder ? Do("Abrir terminal aquí", "\uE756", () => Launch.Terminal(p)) : null, new Separator(), star, forget, Make.Item("Mantener en el dock", () => App.PinToDock(p), "\uE75B"), Do("Propiedades", "\uE946", () => Launch.Properties(p)));
        else if (r.IconPath is { } app) { menu = StartHome.Menu(app, r.Title, Hide, null); if (forget is not null) menu.Items.Insert(2, forget); menu.Items.Insert(2, star); }
        else menu = Make.Menu(Do(r.Kind == Kind.Web ? "Abrir en el navegador" : r.Kind == Kind.Calc ? "Copiar el resultado" : "Ejecutar", "\uE768", () => { Remember(r); r.Run(); }, "Intro"), star, forget);
        if (at is not null) { menu.PlacementTarget = at; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.HorizontalOffset = 60; }
        menu.IsOpen = true;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control; var r = Current;
        if (home.IsVisible)
        {
            if (e.Key is Key.Escape) Hide(); else if (e.Key is Key.Down && box.IsKeyboardFocused) home.FocusFirst(); else return;
            e.Handled = true; return;
        }
        switch (e.Key)
        {
            case Key.Escape: if (box.Text.Length > 0) box.Clear(); else if (mode.Length > 0) SetMode(""); else Hide(); break;
            case Key.Back when mode.Length > 0 && box.Text.Length == 0: SetMode(""); break;
            case Key.Tab: { var m = Finder.Modes; int i = Array.FindIndex(m, x => x.Mode == mode); SetMode(m[(i + (Keyboard.Modifiers == ModifierKeys.Shift ? m.Length - 1 : 1)) % m.Length].Mode); break; }
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: for (int i = 0; i < 6; i++) Move(1, false); break;
            case Key.PageUp: for (int i = 0; i < 6; i++) Move(-1, false); break;
            case Key.Enter: Run(ctrl); break;
            case Key.K when ctrl: case Key.Apps: case Key.F10 when Keyboard.Modifiers == ModifierKeys.Shift: Actions(list.SelectedItem as UIElement); break;
            case Key.C when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && r?.FilePath is { } p: Hide(); ClipboardHistory.Copy(p); break;
            case Key.D when ctrl && r?.Key is { } key: if (!App.Settings.Search.Favorites.Remove(key)) App.Settings.Search.Favorites.Add(key); App.SaveSettings(); _ = UpdateAsync(); break;
            case Key.S when ctrl && r?.Clip is { } c: c.Pinned ^= true; ClipboardHistory.Touch(); _ = UpdateAsync(); break;
            case Key.Delete when r?.Clip is { } c && box.CaretIndex == box.Text.Length: ClipboardHistory.Remove(c); _ = UpdateAsync(); break;
            default: return;
        }
        e.Handled = true;
    }

    void Move(int step, bool around = true)
    {
        int n = list.Items.Count, i = list.SelectedIndex; if (Current is null) return;
        do { i += step; if (!around && (i < 0 || i >= n)) return; i = (i + n) % n; } while (((ListBoxItem)list.Items[i]).Tag is null);
        list.SelectedIndex = i; list.ScrollIntoView(i == 1 ? list.Items[0] : list.SelectedItem);
    }
}
