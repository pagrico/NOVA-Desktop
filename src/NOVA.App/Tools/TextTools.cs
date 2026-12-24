using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nova.App.Clips;
using Nova.App.Ui;
using Nova.Core.Tools;

namespace Nova.App.Tools;

/// <summary>Limpiar y transformar un texto. Actúa sobre lo seleccionado, o sobre todo. Ctrl+Z deshace.</summary>
sealed class TextView : ToolView
{
    readonly TextBox box = Toolbox.Editor("Texto", "Escribe, pega o suelta aquí un archivo de texto", mono: false); readonly TextBlock status = Make.Text("", 12.5, dim: true);

    public TextView()
    {
        box.TextWrapping = TextWrapping.Wrap; box.OnDropFiles(f => Load(new(f)));
        var side = new StackPanel { Width = 238, Margin = new(16, 0, 0, 0) };
        foreach (var g in TextOps.All.GroupBy(o => o.Group))
        {
            var h = Make.Text(g.Key, 12, dim: true, bold: true); h.Margin = new(4, side.Children.Count == 0 ? 0 : 12, 0, 4); side.Children.Add(h);
            foreach (var o in g) { var b = Make.Button(o.Name, () => Run(o.Name, o.Run), ""); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(8, 5, 8, 6); side.Children.Add(b); }
        }
        var find = new TextBox { Tag = "Buscar", Width = 170 }; var with = new TextBox { Tag = "Cambiar por", Width = 170 }; AutomationProperties.SetName(find, "Buscar"); AutomationProperties.SetName(with, "Cambiar por"); var regex = new CheckBox { Content = "Expresión regular", VerticalAlignment = VerticalAlignment.Center };
        var replace = Make.Button("Cambiar todo", () => { if (find.Text.Length > 0) Run("Cambiar", t => regex.IsChecked == true ? Regex.Replace(t, find.Text, with.Text, RegexOptions.Multiline, TimeSpan.FromSeconds(3)) : t.Replace(find.Text, with.Text, StringComparison.CurrentCultureIgnoreCase)); });
        var row = Make.Row(8, find, with, replace, regex); row.Margin = new(0, 10, 0, 0); status.Margin = new(2, 10, 0, 0);
        box.TextChanged += (_, _) => Count(); box.SelectionChanged += (_, _) => Count(); Count();
        var head = Toolbox.Head("Transformar texto", "Se aplica a lo seleccionado, o a todo si no hay nada seleccionado.",
            Make.Button("Abrir…", () => { if (Toolbox.PickFile("Abrir un texto") is { } p) Load(new([p])); }, "", "\uE8E5"), Make.Button("Pegar", () => { if (Toolbox.Pasted() is { } t) box.Text = t; }, "", "\uE77F"), Make.Button("Copiar", () => { if (box.Text.Length > 0) { ClipboardHistory.Copy(box.Text); status.Text = "Copiado."; } }, "Primary", "\uE8C8"));
        var body = new DockPanel(); var scroll = Make.Scroll(side); DockPanel.SetDock(scroll, Dock.Right); body.Children.Add(scroll); body.Children.Add(box);
        Content = Make.Rows((Make.Auto, head), (Make.Star, body), (Make.Auto, row), (Make.Auto, status));
    }

    public override void Load(ToolInput i) { var t = i.Files is { Length: > 0 } f ? Toolbox.Read(Host, f[0]) : i.Text; if (t is not null) { box.Text = t; box.Focus(); } }

    void Count() { bool part = box.SelectionLength > 0; var (c, w, l) = TextOps.Count(part ? box.SelectedText : box.Text); status.Text = $"{(part ? "Selección: " : "")}{c:N0} caracteres   ·   {w:N0} palabras   ·   {l:N0} líneas"; }

    void Run(string name, Func<string, string> op)
    {
        bool part = box.SelectionLength > 0; var text = part ? box.SelectedText : box.Text; if (text.Length == 0) return;
        try { var made = op(text); if (made == text) { status.Text = $"{name}: no había nada que cambiar."; return; } if (!part) box.SelectAll(); box.SelectedText = made; if (!part) box.Select(0, 0); status.Text = $"{name}: hecho. Ctrl+Z lo deshace."; }
        catch (Exception ex) when (ex is FormatException or ArgumentException or RegexMatchTimeoutException or UriFormatException) { status.Text = $"{name}: este texto no se puede convertir así."; }
    }
}

sealed class JsonView : ToolView
{
    readonly TextBox box = Toolbox.Editor("JSON", "Pega aquí un JSON, o suelta un archivo"); readonly TextBlock status = Make.Text("", 13); readonly Button go; readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) }; (int Line, int Column) fault;

    public JsonView()
    {
        var sort = new CheckBox { Content = "Claves de la A a la Z", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) };
        void Run(bool indent) { if (TextOps.Json(box.Text, indent, sort.IsChecked == true).Text is { } t) { box.SelectAll(); box.SelectedText = t; box.Select(0, 0); } else Check(); }
        go = Make.Button("Ir al fallo", Go); go.Visibility = Visibility.Collapsed; timer.Tick += (_, _) => Check(); box.TextChanged += (_, _) => { timer.Stop(); timer.Start(); }; box.OnDropFiles(f => Load(new(f)));
        var head = Toolbox.Head("JSON", "Se comprueba mientras escribes.", sort, Make.Button("Abrir…", () => { if (Toolbox.PickFile("Abrir un JSON", "JSON|*.json|Todos los archivos|*.*") is { } p) Load(new([p])); }, "", "\uE8E5"), Make.Button("Guardar…", () => { if (Toolbox.PickSave("datos.json", "JSON|*.json") is { } p) Toolbox.Save(Host, p, x => File.WriteAllText(x, box.Text)); }, "", "\uE74E"),
            Make.Button("Compactar", () => Run(false)), Make.Button("Copiar", () => ClipboardHistory.Copy(box.Text), "Soft", "\uE8C8"), Make.Button("Dar formato", () => Run(true), "Primary"));
        var foot = Make.Row(12, status, go); foot.Margin = new(2, 12, 0, 0); foot.MinHeight = 34; Content = Make.Rows((Make.Auto, head), (Make.Star, box), (Make.Auto, foot)); Check();
    }

    public override void Load(ToolInput i) { var t = i.Files is { Length: > 0 } f ? Toolbox.Read(Host, f[0]) : i.Text; if (t is null) return; box.Text = TextOps.Json(t, true).Text ?? t; Check(); box.Focus(); }

    void Check()
    {
        timer.Stop(); go.Visibility = Visibility.Collapsed; if (box.Text.Trim().Length == 0) { status.Text = ""; return; }
        var (_, error, line, column) = TextOps.Json(box.Text, false); status.Text = error is null ? "✓  JSON válido" : $"Línea {line}, columna {column}: {error}"; if (error is null) { status.Foreground = Brushes.MediumSeaGreen; return; }
        status.Foreground = Brushes.IndianRed; fault = (line, column); go.Visibility = Visibility.Visible;
    }
    void Go() { int at = box.GetCharacterIndexFromLineIndex(Math.Min(fault.Line, box.LineCount) - 1) + fault.Column - 1; box.Focus(); box.Select(Math.Clamp(at, 0, box.Text.Length), at < box.Text.Length ? 1 : 0); box.ScrollToLine(Math.Max(0, fault.Line - 1)); }
}

sealed class MarkdownView : ToolView
{
    readonly TextBox box = Toolbox.Editor("Markdown", "Escribe aquí. # Título, **negrita**, - lista…"); readonly ContentControl preview = new() { Focusable = false }; readonly TextBlock name = Make.Text("", 12.5, dim: true); readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    string? path; string saved = ""; bool Dirty => box.Text != saved;

    public MarkdownView()
    {
        box.TextWrapping = TextWrapping.Wrap; box.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; timer.Tick += (_, _) => Render(); box.TextChanged += (_, _) => { timer.Stop(); timer.Start(); }; box.OnDropFiles(f => Load(new(f)));
        var head = Toolbox.Head("Editor de Markdown", "A la derecha, cómo queda.", Make.Button("Nuevo", () => { if (CanClose()) { path = null; saved = ""; box.Text = ""; Render(); } }, "", "\uE710"), Make.Button("Abrir…", () => { if (Toolbox.PickFile("Abrir Markdown", "Markdown y texto|*.md;*.markdown;*.txt|Todos los archivos|*.*") is { } p) Load(new([p])); }, "", "\uE8E5"), Make.Button("Guardar", () => Save(), "Primary", "\uE74E"));
        Button B(string glyph, string text, Action run) => Make.Icon(glyph, text, () => { run(); box.Focus(); }, 14);
        var bar = Make.Row(2, B("\uE8DD", "Negrita (Ctrl+B)", () => Wrap("**")), B("\uE8DB", "Cursiva (Ctrl+I)", () => Wrap("*")), B("\uE943", "Código", () => Wrap("`")), B("\uE8D2", "Título", () => Prefix("## ")), B("\uE8FD", "Lista", () => Prefix("- ")), B("\uE73A", "Tareas", () => Prefix("- [ ] ")), B("\uE9B2", "Cita", () => Prefix("> ")), B("\uE71B", "Enlace (Ctrl+K)", Link)); bar.Margin = new(0, 0, 0, 8);
        var card = Make.Card(preview, new(10)); card.Margin = new(12, 0, 0, 0); var body = new Grid { ColumnDefinitions = { new(), new() }, Children = { box, card } }; Grid.SetColumn(card, 1);
        name.Margin = new(2, 10, 0, 0); Content = Make.Rows((Make.Auto, head), (Make.Auto, bar), (Make.Star, body), (Make.Auto, name)); Render();
    }

    public override void Load(ToolInput i)
    {
        if (!CanClose()) return;
        if (i.Files is { Length: > 0 } f) { if (Toolbox.Read(Host, f[0]) is not { } t) return; path = f[0]; saved = box.Text = t; } else if (i.Text is { } text) { path = null; saved = ""; box.Text = text; }
        Render(); box.Focus();
    }

    void Render() { timer.Stop(); double at = preview.Content is RichTextBox old ? old.VerticalOffset : 0; var page = Reading.Page(Reading.Markdown(box.Text)); preview.Content = page; page.Loaded += (_, _) => page.ScrollToVerticalOffset(at); name.Text = (path ?? "Sin guardar") + (Dirty ? "   ·   con cambios" : ""); }

    bool Save()
    {
        var to = path ?? Toolbox.PickSave("Notas.md", "Markdown|*.md|Texto|*.txt"); var text = box.Text;
        if (to is null || !Toolbox.Save(Host, to, p => File.WriteAllText(p, text))) return false;
        path = to; saved = text; Render(); return true;
    }
    public override bool CanClose() => !Dirty || Dialogs.Ask(Host, "Hay cambios sin guardar", $"¿Guardar los cambios de «{(path is null ? "Sin título" : Path.GetFileName(path))}»?", "Cancelar", "Descartar", "Guardar") switch { 1 => Forget(), 2 => Save(), _ => false };
    bool Forget() { saved = box.Text; return true; }

    public override bool HandleKey(Key key, ModifierKeys mods)
    {
        if (mods != ModifierKeys.Control) return false;
        switch (key) { case Key.S: Save(); return true; case Key.B: Wrap("**"); return true; case Key.I: Wrap("*"); return true; case Key.K: Link(); return true; default: return false; }
    }

    void Wrap(string mark)
    {
        var s = box.SelectedText; int at = box.SelectionStart;
        if (s.Length > 2 * mark.Length && s.StartsWith(mark) && s.EndsWith(mark)) box.SelectedText = s[mark.Length..^mark.Length]; else { box.SelectedText = mark + s + mark; box.Select(at + mark.Length, s.Length); }
    }
    void Link() { var s = box.SelectedText; int at = box.SelectionStart; box.SelectedText = $"[{(s.Length > 0 ? s : "texto")}](https://)"; box.Select(at + (s.Length > 0 ? s.Length : 5) + 3 + 8, 0); }
    void Prefix(string mark)
    {
        int from = box.SelectionStart == 0 ? 0 : box.Text.LastIndexOf('\n', box.SelectionStart - 1) + 1, to = box.SelectionStart + box.SelectionLength; box.Select(from, to - from);
        var lines = box.SelectedText.Split('\n'); bool all = lines.All(l => l.StartsWith(mark)); box.SelectedText = string.Join("\n", lines.Select(l => all ? l[mark.Length..] : mark + l)); box.Select(box.SelectionStart + box.SelectionLength, 0);
    }
}

sealed class DiffView : ToolView
{
    readonly TextBox left = Toolbox.Editor("Texto de la izquierda", "Pega el primer texto, o suelta un archivo"), right = Toolbox.Editor("Texto de la derecha", "Pega el segundo, o suelta otro archivo"); readonly TextBlock leftName = Make.Text("Izquierda", 12.5, dim: true), rightName = Make.Text("Derecha", 12.5, dim: true), status = Make.Text("", 12.5, dim: true);
    readonly LazyList<DiffRow> list; readonly Grid editors; readonly Border result; readonly Button compare; readonly CheckBox only = new() { Content = "Solo diferencias", VerticalAlignment = VerticalAlignment.Center }, letters = new() { Content = "Ignorar mayúsculas", VerticalAlignment = VerticalAlignment.Center }, spaces = new() { Content = "Ignorar espacios", VerticalAlignment = VerticalAlignment.Center };
    List<DiffRow> rows = [];

    public DiffView()
    {
        list = new(Row, r => $"{r.Kind switch { DiffKind.Same => "Igual", DiffKind.Changed => "Cambiada", DiffKind.Removed => "Solo a la izquierda", _ => "Solo a la derecha" }}: {(r.LeftNumber > 0 ? r.Left : r.Right)}") { Margin = new(0) };
        list.ItemContainerStyle = new(typeof(ListBoxItem), (Style)Application.Current.Resources[typeof(ListBoxItem)]) { Setters = { new Setter(TemplateProperty, Flat()) } };
        compare = Make.Button("Comparar", () => { if (result!.IsVisible) Edit(); else _ = CompareAsync(); }, "Primary"); var next = Make.Button("Siguiente", () => Jump(1), "", "\uE74B"); var before = Make.Button("Anterior", () => Jump(-1), "", "\uE74A");
        foreach (var c in new[] { only, letters, spaces }) { c.OnToggle(() => { if (result!.IsVisible) _ = CompareAsync(); }); }
        FrameworkElement Side(TextBox t, TextBlock name) { t.OnDropFiles(f => { if (f.Length > 1) Load(new(f)); else Read(t, name, f[0]); }); var open = Make.Button("Abrir…", () => { if (Toolbox.PickFile("Abrir un texto") is { } p) Read(t, name, p); }, "", "\uE8E5"); var h = Make.Sides(name, open); h.Margin = new(4, 0, 0, 6); return Make.Rows((Make.Auto, h), (Make.Star, t)); }
        var a = Side(left, leftName); var b = Side(right, rightName); b.Margin = new(12, 0, 0, 0); Grid.SetColumn(b, 1); editors = new() { ColumnDefinitions = { new(), new() }, Children = { a, b } };
        result = Make.Card(list, new(4)); result.Visibility = Visibility.Collapsed; var bar = Make.Sides(Make.Row(14, only, letters, spaces), Make.Row(2, before, next)); bar.Margin = new(0, 0, 0, 10); status.Margin = new(2, 10, 0, 0);
        Content = Make.Rows((Make.Auto, Toolbox.Head("Comparar textos", "Pega dos textos o abre dos archivos.", compare)), (Make.Auto, bar), (Make.Star, new Grid { Children = { editors, result } }), (Make.Auto, status));
    }

    static ControlTemplate Flat() { var b = new FrameworkElementFactory(typeof(Border)); b.SetValue(Border.BackgroundProperty, Brushes.Transparent); b.AppendChild(new(typeof(ContentPresenter))); return new(typeof(ListBoxItem)) { VisualTree = b }; }
    bool Read(TextBox t, TextBlock name, string path) { if (Toolbox.Read(Host, path) is not { } text) return false; t.Text = text; name.Text = path; Edit(); return true; }
    void Edit() { result.Visibility = Visibility.Collapsed; editors.Visibility = Visibility.Visible; compare.Rename("Comparar"); status.Text = ""; }

    public override void Load(ToolInput i)
    {
        if (i.Files is { Length: > 1 } f) { if (Read(left, leftName, f[0]) && Read(right, rightName, f[1])) _ = CompareAsync(); }
        else if (i.Files is { Length: 1 } one) { if (left.Text.Length == 0) Read(left, leftName, one[0]); else if (Read(right, rightName, one[0])) _ = CompareAsync(); }
        else if (i.Text is { } t) { Edit(); if (left.Text.Length == 0) left.Text = t; else { right.Text = t; _ = CompareAsync(); } }
    }

    async Task CompareAsync()
    {
        string a = left.Text, b = right.Text; bool c = letters.IsChecked == true, s = spaces.IsChecked == true; compare.IsEnabled = false; status.Text = "Comparando…";
        try { rows = await Task.Run(() => TextDiff.Compare(a, b, c, s)); } finally { compare.IsEnabled = true; }
        int changed = rows.Count(r => r.Kind == DiffKind.Changed), gone = rows.Count(r => r.Kind == DiffKind.Removed), added = rows.Count(r => r.Kind == DiffKind.Added);
        list.ItemsSource = only.IsChecked == true ? rows.Where(r => r.Kind != DiffKind.Same).ToList() : rows; editors.Visibility = Visibility.Collapsed; result.Visibility = Visibility.Visible; compare.Rename("Volver a los textos");
        status.Text = changed + gone + added == 0 ? "Son iguales." : string.Join("   ·   ", new[] { (changed, changed == 1 ? "línea cambiada" : "líneas cambiadas"), (gone, "solo a la izquierda"), (added, "solo a la derecha") }.Where(x => x.Item1 > 0).Select(x => $"{x.Item1:N0} {x.Item2}")); Jump(1, first: true);
    }

    void Jump(int step, bool first = false)
    {
        if (list.ItemsSource is not List<DiffRow> l || l.Count == 0) return; int i = first ? -1 : list.SelectedIndex;
        // Salta de bloque en bloque de cambios, no de línea en línea.
        for (int k = i + step; k >= 0 && k < l.Count; k += step) if (l[k].Kind != DiffKind.Same && (k == 0 || only.IsChecked == true || l[k - 1].Kind == DiffKind.Same)) { list.SelectedIndex = k; list.ScrollIntoView(l[Math.Min(l.Count - 1, k + 6)]); list.ScrollIntoView(l[k]); return; }
    }

    static readonly Brush Red = Frozen(0x38, 0xE0, 0x5A, 0x5A), Green = Frozen(0x34, 0x3F, 0xB9, 0x70), RedStrong = Frozen(0x80, 0xE0, 0x5A, 0x5A), GreenStrong = Frozen(0x78, 0x3F, 0xB9, 0x70);
    static SolidColorBrush Frozen(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }

    static UIElement Row(DiffRow r)
    {
        var (start, leftEnd, rightEnd) = r.Kind == DiffKind.Changed ? r.Middle() : default; var g = new Grid { ColumnDefinitions = { new() { Width = new(48) }, new(), new() { Width = new(48) }, new() } };
        void Cell(int column, int number, string text, Brush? back, Brush strong, int from, int to)
        {
            var n = Make.Text(number > 0 ? $"{number}" : "", 11.5, dim: true); n.TextAlignment = TextAlignment.Right; n.Padding = new(0, 2, 10, 0); n.VerticalAlignment = VerticalAlignment.Stretch; n.Background = back; Grid.SetColumn(n, column); g.Children.Add(n);
            if (text.Length > 2000) { text = text[..2000] + "…"; from = Math.Min(from, 2000); to = Math.Min(to, 2000); }
            var t = Make.Text("", 12.5, wrap: true); t.FontFamily = Reading.Mono; t.Background = back; t.Padding = new(4, 2, 8, 2); t.VerticalAlignment = VerticalAlignment.Stretch; Grid.SetColumn(t, column + 1); g.Children.Add(t);
            if (to > from) { t.Inlines.Add(new Run(text[..from])); t.Inlines.Add(new Run(text[from..to]) { Background = strong }); t.Inlines.Add(new Run(text[to..])); } else t.Text = text;
        }
        Cell(0, r.LeftNumber, r.Left, r.Kind is DiffKind.Changed or DiffKind.Removed ? Red : null, RedStrong, start, leftEnd); Cell(2, r.RightNumber, r.Right, r.Kind is DiffKind.Changed or DiffKind.Added ? Green : null, GreenStrong, start, rightEnd); return g;
    }
}
