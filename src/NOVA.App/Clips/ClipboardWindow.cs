using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nova.App.Files;
using Nova.App.Quick;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.App.Tools;
using Nova.Core;
using Nova.Core.Files;

namespace Nova.App.Clips;

/// <summary>El historial del portapapeles, con vista previa, fijados y categorías.</summary>
public sealed class ClipboardWindow : NovaWindow
{
    static ClipboardWindow? open;
    /// <summary>La ventana que se estaba usando: es donde se pega.</summary>
    static nint target;
    public static void Toggle()
    {
        if (open is { IsActive: true }) { open.Close(); return; }
        var h = Native.GetForegroundWindow(); target = WindowTracker.IsAppWindow(h) ? h : 0;
        open = App.ShowOne(() => new ClipboardWindow()); open.search.Focus();
    }

    static ClipSettings S => App.Settings.Clips;
    readonly TextBox search = new() { Tag = "Buscar en lo copiado", Padding = new(12, 8, 12, 8) }; readonly WrapPanel chips = new() { Margin = new(0, 10, 0, 8) };
    readonly ListBox list = new() { Margin = new(-8, 0, 0, 0) }; readonly ContentControl preview = new() { Focusable = false }; readonly TextBlock status = Make.Text("", 12, dim: true); readonly Button pause;
    /// <summary>Lo que se enseña: «», «pin», un <see cref="ClipKind"/> o «#categoría».</summary>
    string filter = "";

    protected override string DockId => "nova:clipboard";
    public ClipboardWindow() : base("NOVA Portapapeles", 940, 640)
    {
        Icon = App.IconImage; MinWidth = 640; MinHeight = 400; AutomationProperties.SetName(search, "Buscar en lo copiado"); AutomationProperties.SetName(list, "Lo copiado");
        pause = Make.Button("Pausar", () => { if (!App.Settings.ClipboardHistory) { App.Settings.ClipboardHistory = true; App.SaveSettings(); } else ClipboardHistory.Paused ^= true; Draw(); }, "");
        var clear = Make.Button("Vaciar", Clear, "", "\uE74D"); var options = Make.Icon("\uE713", "Opciones y privacidad", () => App.ShowSettings("Portapapeles"));
        var top = Make.Sides(search, Make.Row(4, pause, clear, options)); search.Margin = new(0, 0, 10, 0);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel); var body = new Grid(); body.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MinWidth = 260 }); body.ColumnDefinitions.Add(new() { Width = new(1.25, GridUnitType.Star) });
        var card = Make.Card(preview, new(16)); card.Margin = new(14, 0, 0, 0); Grid.SetColumn(card, 1); body.Children.Add(list); body.Children.Add(card);
        status.Margin = new(0, 10, 0, 0); var all = Make.Rows((Make.Auto, top), (Make.Auto, chips), (Make.Star, body), (Make.Auto, status)); all.Margin = new(20, 4, 20, 14); Content = all;

        search.TextChanged += (_, _) => Draw(); list.SelectionChanged += (_, _) => Preview();
        list.MouseDoubleClick += (_, e) => { if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is not null) Paste(); };
        list.ContextMenu = new(); list.ContextMenuOpening += (_, e) => { e.Handled = true; if (Current is { } c) Menu(c).IsOpen = true; };
        PreviewKeyDown += OnKey; ClipboardHistory.Changed += Draw; Closed += (_, _) => { ClipboardHistory.Changed -= Draw; open = null; }; Draw();
    }

    Clip? Current => (list.SelectedItem as ListBoxItem)?.Tag as Clip;

    // ---------- Lista ----------

    void Draw()
    {
        var keep = Current; bool off = !App.Settings.ClipboardHistory, paused = ClipboardHistory.Paused;
        pause.Content = Make.Row(8, Make.Glyph(off || paused ? "\uE768" : "\uE769", 14), Make.Text(off ? "Encender" : paused ? "Reanudar" : "Pausar")); AutomationProperties.SetName(pause, off ? "Encender el historial" : paused ? "Reanudar" : "Pausar"); pause.ToolTip = off || paused ? null : "Deja de guardar lo que copies hasta que lo reanudes";
        DrawChips(); list.Items.Clear(); var q = search.Text.Trim(); var found = ClipboardHistory.Items.Where(Fits).Where(c => q.Length == 0 || c.Text.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Source.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var c in found.OrderByDescending(c => c.Pinned)) { var i = new ListBoxItem { Content = Row(c), Tag = c }; AutomationProperties.SetName(i, c.Text.Length > 120 ? c.Text[..120] : c.Text); list.Items.Add(i); if (c == keep) list.SelectedItem = i; }
        if (list.SelectedItem is null && list.Items.Count > 0) list.SelectedIndex = 0;
        if (list.Items.Count == 0) Empty(off, paused, q);
        status.Text = off ? "El historial está apagado: no se guarda nada." : paused ? "En pausa: lo que copies ahora no se guarda." : $"{(ClipboardHistory.Items.Count == 1 ? "1 elemento" : ClipboardHistory.Items.Count + " elementos")}   ·   {(S.Save switch { ClipSave.All => "Se guarda cifrado en este equipo", ClipSave.Kept => "Solo lo fijado se guarda en el disco, cifrado", _ => "Solo en memoria: se olvida al cerrar NOVA" })}{(S.Hours > 0 ? $"   ·   Caduca en {SettingsWindow.Hours(S.Hours)}" : "")}";
    }

    bool Fits(Clip c) => filter.Length == 0 || (filter == "pin" ? c.Pinned : filter[0] == '#' ? c.Group == filter[1..] : c.Kind.ToString() == filter);

    void DrawChips()
    {
        chips.Children.Clear(); if (filter.StartsWith('#') && !S.Groups.Contains(filter[1..])) filter = "";
        void Chip(string id, string name, string glyph)
        {
            var b = Make.Button(name, () => { filter = id; Draw(); }, id == filter ? "Soft" : ""); b.Padding = new(10, 5, 11, 6); b.Margin = new(0, 0, 2, 2); b.Content = Make.Row(7, Make.Glyph(glyph, 12, id == filter ? "Accent" : "Dim"), Make.Text(name, 12.5, dim: id != filter)); chips.Children.Add(b);
            if (id.StartsWith('#')) b.ContextMenu = Make.Menu(Make.Item("Cambiar nombre…", () => Rename(name), "\uE8AC"), Make.Item("Eliminar la categoría", () => { foreach (var c in ClipboardHistory.Items.Where(c => c.Group == name)) c.Group = ""; S.Groups.Remove(name); App.SaveSettings(); ClipboardHistory.Touch(); }, "\uE74D"));
        }
        Chip("", "Todo", "\uE71D"); Chip("pin", "Fijado", "\uE718"); Chip("Text", "Texto", "\uE8D2"); Chip("Link", "Enlaces", "\uE71B"); Chip("Image", "Imágenes", "\uEB9F"); Chip("Files", "Archivos", "\uE8B7"); Chip("Color", "Colores", "\uE790");
        foreach (var g in S.Groups) Chip("#" + g, g, "\uE8EC");
        chips.Children.Add(Make.Icon("\uE710", "Categoría nueva", () => NewGroup(), 12));
    }

    string? NewGroup()
    {
        if (Dialogs.Prompt(this, "Categoría nueva", "Ponle un nombre:")?.Trim() is not { Length: > 0 } name) return null;
        if (!S.Groups.Contains(name)) { S.Groups.Add(name); App.SaveSettings(); Draw(); } return name;
    }
    void Rename(string old)
    {
        if (Dialogs.Prompt(this, "Cambiar nombre", "Nombre de la categoría:", old)?.Trim() is not { Length: > 0 } name || S.Groups.Contains(name)) return;
        S.Groups[S.Groups.IndexOf(old)] = name; foreach (var c in ClipboardHistory.Items.Where(c => c.Group == old)) c.Group = name; if (filter == "#" + old) filter = "#" + name; App.SaveSettings(); ClipboardHistory.Touch();
    }

    static UIElement Row(Clip c)
    {
        FrameworkElement icon = c.Kind switch
        {
            ClipKind.Image => Picture(c), ClipKind.Color => new Border { CornerRadius = new(8), Background = Brush(c.Text), BorderThickness = new(1) }.Res(Border.BorderBrushProperty, "Line"),
            ClipKind.Files => FileIcon(c.Files![0]), ClipKind.Link => new Border { Child = Make.Glyph("\uE71B", 16, "Accent") }, _ => new Border { Child = Make.Glyph("\uE8D2", 16, "Dim") },
        };
        icon.Width = 40; icon.Height = 32; icon.Margin = new(0, 0, 12, 0); DockPanel.SetDock(icon, Dock.Left);
        var text = Make.Text(string.Join(" ", (c.Text.Length > 200 ? c.Text[..200] : c.Text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), 13); var about = Make.Text(string.Join("  ·  ", new[] { When(c.When), c.Source, c.Group }.Where(x => x.Length > 0)), 11.5, dim: true);
        var row = new DockPanel { Children = { icon } }; if (c.Pinned) { var pin = Make.Glyph("\uE840", 12, "Accent"); pin.Margin = new(8, 0, 2, 0); DockPanel.SetDock(pin, Dock.Right); row.Children.Add(pin); }
        row.Children.Add(Make.Column(1, text, about)); return row;
    }
    static string When(DateTime t) => t.Date == DateTime.Today ? $"{t:HH:mm}" : t.Date == DateTime.Today.AddDays(-1) ? $"Ayer, {t:HH:mm}" : $"{t:d MMM, HH:mm}";
    static Border Picture(Clip c) => new() { CornerRadius = new(6), Background = new ImageBrush(ClipboardHistory.Unpack(c.Image!, 80)) { Stretch = Stretch.UniformToFill } };
    static Image FileIcon(string path) { var i = new Image { Width = 28, Height = 28 }; _ = StartHome.Load(i, path, 64); return i; }
    static SolidColorBrush Brush(string text) => ClipText.ColorOf(text) is { } x ? new(Color.FromRgb(x.R, x.G, x.B)) : Brushes.Transparent;

    // ---------- Vista previa ----------

    void Empty(bool off, bool paused, string q)
    {
        var icon = Make.Glyph("\uE77F", 34, "Dim"); var title = Make.Text(q.Length > 0 || filter.Length > 0 ? "Nada por aquí" : off ? "El historial está apagado" : "Aún no has copiado nada", 15, bold: true); title.HorizontalAlignment = HorizontalAlignment.Center;
        var about = Make.Text(q.Length > 0 ? $"Nada de lo copiado coincide con «{q}»." : filter.Length > 0 ? "Aquí saldrá lo que copies de este tipo, o lo que añadas a la categoría." : off ? "Enciéndelo y lo que copies con Ctrl+C quedará aquí a mano." : "Lo que copies con Ctrl+C aparecerá aquí: textos, imágenes, enlaces y archivos.", 13, dim: true, wrap: true); about.TextAlignment = TextAlignment.Center; about.MaxWidth = 300;
        var c = Make.Column(10, icon, title, about); c.VerticalAlignment = VerticalAlignment.Center; preview.Content = c;
    }

    void Preview()
    {
        if (Current is not { } c) return;
        UIElement view = c.Kind switch
        {
            ClipKind.Image => new Image { Source = ClipboardHistory.Unpack(c.Image!, 1600), StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Center },
            ClipKind.Files => Files(c.Files!),
            ClipKind.Color => Swatch(c),
            _ => Page(c.Text),
        };
        var size = c.Image is not null ? $"{c.Text}, {Nova.Core.Files.Format.Size(c.Image.Length)}" : c.Files is { } f ? f.Length == 1 ? "1 archivo" : $"{f.Length} archivos" : $"{c.Text.Length:N0} caracteres{(c.Text.AsSpan().Count('\n') is > 0 and var n ? $", {n + 1:N0} líneas" : "")}{(c.Html ?? c.Rtf) switch { null => "", _ => ", con formato" }}";
        var info = Make.Text(string.Join("  ·  ", new[] { size, When(c.When), c.Source }.Where(x => x.Length > 0)), 12, dim: true); info.Margin = new(0, 12, 0, 12);
        var more = Make.Icon("\uE712", "Más acciones", () => { }); more.Click += (_, _) => Menu(c).OpenBelow(more);
        var actions = Make.Sides(Make.Row(6, Make.Button("Pegar", () => Paste(), "Primary", "\uE77F"), Make.Button("Copiar", () => ClipboardHistory.Put(c), "Soft", "\uE8C8")), Make.Row(2, Make.Icon(c.Pinned ? "\uE77A" : "\uE718", c.Pinned ? "Dejar de fijar" : "Fijar", () => Pin(c)), Make.Icon("\uE74D", "Borrar", () => ClipboardHistory.Remove(c)), more));
        ((Button)((StackPanel)actions.Children[1]).Children[0]).IsEnabled = target != 0; preview.Content = Make.Rows((Make.Star, view), (Make.Auto, info), (Make.Auto, actions));

        static UIElement Page(string text) => new TextBox { Text = text.Length > 100_000 ? text[..100_000] + "\n…" : text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new(0), Background = Brushes.Transparent, Padding = new(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top, FontSize = 13.5 };
        static UIElement Swatch(Clip c)
        {
            var (r, g, b) = ClipText.ColorOf(c.Text)!.Value; var values = Make.Column(4, Make.Text($"#{r:X2}{g:X2}{b:X2}", 18, bold: true), Make.Text($"rgb({r}, {g}, {b})", 13, dim: true)); values.Margin = new(0, 14, 0, 0);
            return Make.Rows((Make.Star, new Border { Background = Brush(c.Text), CornerRadius = new(12) }), (Make.Auto, values));
        }
        static UIElement Files(string[] files)
        {
            var s = new StackPanel();
            foreach (var f in files.Take(200))
            {
                var icon = FileIcon(f); icon.Margin = new(0, 0, 12, 0); DockPanel.SetDock(icon, Dock.Left);
                var b = Make.Button(Path.GetFileName(f), () => App.OpenFiles(f), ""); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new(6); b.ToolTip = "Mostrar en NOVA Files"; b.Content = new DockPanel { Children = { icon, Make.Column(1, Make.Text(Path.GetFileName(f) is { Length: > 0 } n ? n : f, 13), Make.Text(Path.GetDirectoryName(f) ?? "", 11.5, dim: true)) } }; s.Children.Add(b);
            }
            return Make.Scroll(s);
        }
    }

    // ---------- Acciones ----------

    static void Pin(Clip c) { c.Pinned ^= true; ClipboardHistory.Touch(); }

    void Paste(bool plain = false)
    {
        if (Current is not { } c) return;
        if (target == 0) { ClipboardHistory.Put(c, plain); return; }
        Close(); WindowTracker.Focus(target); ClipboardHistory.Paste(c, plain);
    }

    ContextMenu Menu(Clip c)
    {
        var groups = new List<object>(); void Into(string g) { c.Group = g; ClipboardHistory.Touch(); }
        foreach (var g in S.Groups) groups.Add(Make.Item(g, () => Into(c.Group == g ? "" : g), check: c.Group == g));
        if (groups.Count > 0) groups.Add(new Separator()); groups.Add(Make.Item("Categoría nueva…", () => { if (NewGroup() is { } g) Into(g); }, "\uE710"));
        return Make.Menu(
            target != 0 ? Make.Item("Pegar", () => Paste(), "\uE77F", "Intro") : null, target != 0 && (c.Html ?? c.Rtf) is not null ? Make.Item("Pegar sin formato", () => Paste(true), "\uE8D2", "Mayús+Intro") : null,
            Make.Item("Copiar", () => ClipboardHistory.Put(c), "\uE8C8", "Ctrl+C"), (c.Html ?? c.Rtf) is not null ? Make.Item("Copiar sin formato", () => ClipboardHistory.Put(c, true), "\uE8E9") : null,
            c.Kind == ClipKind.Link ? Make.Item("Abrir en el navegador", () => Launch.Open(c.Text.Trim()), "\uE774") : null, c.Files is { } f ? Make.Item("Mostrar en NOVA Files", () => App.OpenFiles(f[0]), "\uE8DA") : null,
            c.Files is { Length: > 0 } files ? Make.Item("Copiar las rutas", () => ClipboardHistory.Copy(string.Join(Environment.NewLine, files)), "\uE8EF") : Make.Item("Guardar como archivo…", () => Save(c), "\uE74E"), InTools(c), new Separator(),
            Make.Item(c.Pinned ? "Dejar de fijar" : "Fijar", () => Pin(c), c.Pinned ? "\uE77A" : "\uE718", "Ctrl+S"), Make.Sub("Categoría", "\uE8EC", [.. groups]), new Separator(), Make.Item("Borrar", () => ClipboardHistory.Remove(c), "\uE74D", "Supr"));
    }

    static MenuItem? InTools(Clip c)
    {
        MenuItem I(string text, string id, string glyph) => Make.Item(text, () => Toolbox.Open(id, c.Image is not null ? new(Image: ClipboardHistory.Unpack(c.Image)) : c.Files is not null ? new(c.Files) : new(Text: c.Text)), glyph);
        if (c.Files is { } f) return f.All(p => FileKinds.Of(p) is FileKind.Image or FileKind.Audio or FileKind.Video) ? I("Convertir a otro formato…", "convert", "\uE8AF") : null;
        if (c.Image is { } png) return Make.Sub("Herramientas", "\uE90F", Make.Item("Anotar", () => Capture.Edit(ClipboardHistory.Unpack(png)), "\uE70F"), Make.Item("Copiar el texto que se ve", () => _ = Capture.CopyTextAsync(ClipboardHistory.Unpack(png)), "\uE8C1"), I("Leer código QR", "qr", "\uED14"));
        return Make.Sub("Herramientas", "\uE90F", I("Transformar texto", "text", "\uE8D2"), I("Comparar con otro texto", "diff", "\uE8AB"), c.Text.TrimStart() is ['{' or '[', ..] ? I("Ordenar y validar JSON", "json", "\uE943") : I("Abrir como Markdown", "markdown", "\uE8A5"), I("Crear código QR", "qr", "\uED14"));
    }

    void Save(Clip c)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Title = "Guardar", FileName = $"Copiado {c.When:yyyy-MM-dd HH.mm}", Filter = c.Image is not null ? "Imagen PNG|*.png" : "Texto|*.txt|Todos los archivos|*.*" }; if (d.ShowDialog(this) != true) return;
        try { if (c.Image is not null) File.WriteAllBytes(d.FileName, c.Image); else File.WriteAllText(d.FileName, c.Text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.Error(this, "No se pudo guardar", ex.Message); }
    }

    void Clear()
    {
        int kept = ClipboardHistory.Items.Count(c => c.Kept), rest = ClipboardHistory.Items.Count - kept; if (kept + rest == 0) return;
        if (kept == 0 || rest == 0) { if (Dialogs.Confirm(this, "Vaciar el historial", kept == 0 ? $"Se borrará lo copiado ({rest}). No se puede deshacer." : $"Solo queda lo fijado o con categoría ({kept}). Si lo borras no se puede deshacer.", "Borrar")) ClipboardHistory.Clear(true); return; }
        int answer = Dialogs.Ask(this, "Vaciar el historial", $"Hay {rest} sin fijar y {kept} fijados o con categoría. No se puede deshacer.", "Cancelar", "Borrarlo todo", "Borrar lo no fijado"); if (answer > 0) ClipboardHistory.Clear(answer == 1);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, typing = search.IsKeyboardFocused, reading = e.OriginalSource is TextBox && !typing;
        switch (e.Key)
        {
            case Key.Escape when search.Text.Length > 0: search.Clear(); break;
            case Key.Escape: Close(); break;
            case Key.Down when typing: case Key.Up when typing: { int n = list.Items.Count; if (n > 0) { list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, n - 1); list.ScrollIntoView(list.SelectedItem); } break; }
            case Key.Enter when !reading && e.OriginalSource is not Button: Paste(Keyboard.Modifiers == ModifierKeys.Shift); break;
            case Key.C when ctrl && !reading && search.SelectionLength == 0 && Current is { } c: ClipboardHistory.Put(c); break;
            case Key.S when ctrl && Current is { } c: Pin(c); break;
            case Key.F when ctrl: search.Focus(); search.SelectAll(); break;
            case Key.Delete when !reading && (!typing || search.CaretIndex == search.Text.Length) && Current is { } c: { int i = list.SelectedIndex; ClipboardHistory.Remove(c); if (list.Items.Count > 0) list.SelectedIndex = Math.Min(i, list.Items.Count - 1); break; }
            default: return;
        }
        e.Handled = true;
    }
}
