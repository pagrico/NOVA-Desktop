using System.Collections;
using System.Collections.Specialized;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nova.App.Clips;
using Nova.App.Ui;
using Nova.Core.Files;
using Nova.Core.Tools;

namespace Nova.App.Tools;

sealed record LogLine(int Index, int Number, string Text) { public bool Equals(LogLine? o) => o?.Index == Index; public override int GetHashCode() => Index; }

/// <summary>Las líneas de un archivo como una lista normal, sin tenerlas en memoria: se leen al pedirlas.</summary>
sealed class LogLines(LineFile file, List<int>? only) : IList, INotifyCollectionChanged
{
    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    int count = only?.Count ?? file.Count;
    public void Grow() { if (only is not null || count == file.Count) return; count = file.Count; CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Reset)); }
    public int Count => count;
    public object? this[int i] { get { int n = only?[i] ?? i; return new LogLine(i, n + 1, file[n]); } set => throw new NotSupportedException(); }
    public int IndexOf(object? o) => o is LogLine l && l.Index < count ? l.Index : -1;
    public bool Contains(object? o) => IndexOf(o) >= 0;
    public IEnumerator GetEnumerator() { for (int i = 0; i < count; i++) yield return this[i]; }
    public bool IsReadOnly => true; public bool IsFixedSize => false; public bool IsSynchronized => false; public object SyncRoot => this;
    public void CopyTo(Array a, int at) { for (int i = 0; i < count; i++) a.SetValue(this[i], at + i); }
    public int Add(object? o) => throw new NotSupportedException(); public void Clear() => throw new NotSupportedException(); public void Insert(int i, object? o) => throw new NotSupportedException(); public void Remove(object? o) => throw new NotSupportedException(); public void RemoveAt(int i) => throw new NotSupportedException();
}

sealed partial class LogView : ToolView
{
    const int MaxFound = 100_000;
    readonly LazyList<LogLine> list = new(Row, l => $"{l.Number}: {l.Text}") { SelectionMode = SelectionMode.Extended }; readonly TextBlock name = Make.Text("", 12.5, dim: true), status = Make.Text("", 12.5, dim: true); readonly TextBox search = new() { Tag = "Filtrar", Width = 230 }, detail = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = Reading.Mono, MaxHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly CheckBox problems = new() { Content = "Solo errores y avisos", VerticalAlignment = VerticalAlignment.Center }, follow = new() { Content = "Seguir en directo", VerticalAlignment = VerticalAlignment.Center }; readonly ContentControl body = new() { Focusable = false }; readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(1) }, typing = new() { Interval = TimeSpan.FromMilliseconds(350) };
    LineFile? file; LogLines? lines; CancellationTokenSource reading = new(), filtering = new(); bool busy;

    public LogView()
    {
        AutomationProperties.SetName(search, "Filtrar"); AutomationProperties.SetName(detail, "Línea completa"); this.OnDropFiles(f => Load(new(f)));
        var open = Make.Button("Abrir…", () => { if (Toolbox.PickFile("Abrir un texto o registro", "Registros y textos|*.log;*.txt;*.csv;*.json;*.xml|Todos los archivos|*.*") is { } p) Load(new([p])); }, "Primary", "\uE8E5");
        var bar = Make.Sides(Make.Row(14, search, problems, follow), Make.Row(2, Make.Icon("\uE74A", "Ir al principio", () => { if (list.Items.Count > 0) list.ScrollIntoView(lines![0]!); }), Make.Icon("\uE74B", "Ir al final", ToEnd))); bar.Margin = new(0, 0, 0, 10);
        var empty = Make.Column(12, Make.Glyph("\uE9F9", 36, "Dim"), Make.Text("Suelta aquí un archivo de texto. Da igual lo que ocupe.", 13.5, dim: true)); empty.VerticalAlignment = VerticalAlignment.Center; empty.HorizontalAlignment = HorizontalAlignment.Center; body.Content = empty;
        detail.Margin = new(0, 10, 0, 0); detail.Visibility = Visibility.Collapsed; status.Margin = new(2, 10, 0, 0); name.Margin = new(2, 0, 0, 10);
        Content = Make.Rows((Make.Auto, Toolbox.Head("Visor de textos grandes", "Lee solo lo que se ve, así que abre registros de varios gigas.", open)), (Make.Auto, bar), (Make.Auto, name), (Make.Star, Make.Card(body, new(4))), (Make.Auto, detail), (Make.Auto, status));
        list.SelectionChanged += (_, _) => { detail.Visibility = list.SelectedItem is LogLine ? Visibility.Visible : Visibility.Collapsed; detail.Text = (list.SelectedItem as LogLine)?.Text ?? ""; };
        list.ContextMenu = Make.Menu(Make.Item("Copiar", Copy, "\uE8C8", "Ctrl+C"), Make.Item("Ver en su sitio", InPlace, "\uE8DA"));
        search.TextChanged += (_, _) => { typing.Stop(); typing.Start(); }; typing.Tick += (_, _) => { typing.Stop(); _ = FilterAsync(); }; problems.OnToggle(() => _ = FilterAsync());
        watch.Tick += (_, _) => _ = WatchAsync(); follow.OnToggle(() => { if (follow.IsChecked == true) { watch.Start(); ToEnd(); } else watch.Stop(); });
        Loaded += (_, _) => { if (follow.IsChecked == true) watch.Start(); if (Host is { } w) { w.Closed -= Stop; w.Closed += Stop; } }; Unloaded += (_, _) => watch.Stop();
    }
    void Stop(object? s, EventArgs e) { reading.Cancel(); filtering.Cancel(); watch.Stop(); file?.Dispose(); file = null; }

    public override async void Load(ToolInput i)
    {
        if (i.Files is not { Length: > 0 } f) return;
        reading.Cancel(); filtering.Cancel(); reading = new(); var ct = reading.Token; LineFile next;
        try { next = new(f[0]); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.Error(Host, "No se pudo abrir", ex.Message); return; }
        var before = file; file = null; search.Text = ""; problems.IsChecked = false; typing.Stop(); before?.Dispose(); file = next; name.Text = f[0]; lines = new(next, null); list.ItemsSource = lines; body.Content = list; var clock = System.Diagnostics.Stopwatch.StartNew(); busy = true;
        try { await Task.Run(() => next.Scan(ct, () => { if (clock.ElapsedMilliseconds < 150) return; clock.Restart(); Dispatcher.BeginInvoke(() => { if (file == next) { lines?.Grow(); if (!Filtered) status.Text = $"Leyendo… {next.Progress:P0}"; } }); }), ct); }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
        catch (IOException ex) { Dialogs.Error(Host, "No se pudo leer entero", ex.Message); }
        finally { if (file == next) busy = false; }
        if (file == next) { if (Filtered) _ = FilterAsync(); else { lines?.Grow(); Say(); } }
    }

    bool Filtered => search.Text.Length > 0 || problems.IsChecked == true;
    void Say() { if (file is null) return; status.Text = !Filtered ? $"{file.Count:N0} líneas   ·   {Format.Size(file.Length)}" : $"{lines!.Count:N0}{(lines.Count >= MaxFound ? " o más" : "")} de {file.Count:N0} líneas"; }

    async Task FilterAsync()
    {
        if (file is not { } f) return; filtering.Cancel(); filtering = new(); var ct = filtering.Token; var text = search.Text; bool bad = problems.IsChecked == true;
        if (text.Length == 0 && !bad) { list.ItemsSource = lines = new(f, null); Say(); return; }
        status.Text = "Buscando…";
        try { var found = await Task.Run(() => f.Find(l => (text.Length == 0 || l.Contains(text, StringComparison.OrdinalIgnoreCase)) && (!bad || Level(l) > 0), MaxFound, ct), ct); if (!ct.IsCancellationRequested) { list.ItemsSource = lines = new(f, found); Say(); } }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
    }

    async Task WatchAsync()
    {
        if (file is not { } f || busy) return; busy = true; int before = f.Count;
        try { await Task.Run(() => f.Scan(default)); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { return; } finally { busy = false; }
        if (f.Count == before || file != f) return; if (Filtered) await FilterAsync(); else { lines?.Grow(); Say(); } ToEnd();
    }

    void ToEnd() { if (lines is { Count: > 0 } l) list.ScrollIntoView(l[l.Count - 1]!); }
    void Copy() { if (list.SelectedItems.Count > 0) ClipboardHistory.Copy(string.Join(Environment.NewLine, list.SelectedItems.Cast<LogLine>().OrderBy(l => l.Index).Select(l => l.Text))); }
    void InPlace() { if (list.SelectedItem is not LogLine l || file is null) return; search.Text = ""; problems.IsChecked = false; typing.Stop(); list.ItemsSource = lines = new(file, null); Say(); int at = l.Number - 1; list.SelectedIndex = at; Dispatcher.BeginInvoke(() => list.ScrollIntoView(lines[at]!), DispatcherPriority.Loaded); }
    public override bool HandleKey(Key key, ModifierKeys mods)
    {
        if (mods == ModifierKeys.Control && key == Key.F) { search.Focus(); search.SelectAll(); return true; }
        if (mods == ModifierKeys.Control && key == Key.C && list.IsKeyboardFocusWithin) { Copy(); return true; }
        return false;
    }

    static int Level(string l) => Error().IsMatch(l) ? 2 : Warning().IsMatch(l) ? 1 : 0;
    [GeneratedRegex(@"\b(error|err|fatal|critical|exception|fail(ed|ure)?|fallo)\b", RegexOptions.IgnoreCase)] private static partial Regex Error();
    [GeneratedRegex(@"\b(warn(ing)?|aviso|advertencia)\b", RegexOptions.IgnoreCase)] private static partial Regex Warning();

    static UIElement Row(LogLine l)
    {
        var n = Make.Text($"{l.Number}", 11.5, dim: true); n.Width = 72; n.TextAlignment = TextAlignment.Right; n.Margin = new(0, 0, 14, 0); DockPanel.SetDock(n, Dock.Left);
        var t = Make.Text(l.Text.Length > 600 ? l.Text[..600] : l.Text, 12.5); t.FontFamily = Reading.Mono; if (Level(l.Text) is > 0 and var v) t.Foreground = v == 2 ? Brushes.IndianRed : Brushes.Goldenrod;
        return new DockPanel { Children = { n, t }, Margin = new(0, -4, 0, -4) };
    }
}
