using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core.Files;
using Nova.Core.Tools;

namespace Nova.App.Tools;

/// <summary>Compara dos carpetas y copia lo que falta. Nunca borra ni sobrescribe sin preguntar.</summary>
public sealed class CompareWindow : NovaWindow
{
    CancellationTokenSource cts = new();

    public CompareWindow(string left, string right) : base("Comparar carpetas", 980, 660)
    {
        List<CompareItem> items = [];
        TextBox Box(string value, string name) { var t = new TextBox { Text = value, Tag = name }; AutomationProperties.SetName(t, name); return t; }
        var a = Box(left, "Carpeta izquierda"); var b = Box(right, "Carpeta derecha");
        UIElement Pick(TextBox t) { var btn = Make.Icon("\uE8B7", "Elegir carpeta", () => { if (Dialogs.PickFolder("Elige una carpeta", t.Text) is { } p) t.Text = p; }); DockPanel.SetDock(btn, Dock.Right); return new DockPanel { Children = { btn, t } }; }
        var hash = new CheckBox { Content = "Comparar contenido (más lento y exacto)" }; var same = new CheckBox { Content = "Mostrar iguales" };
        var list = new ListBox { Margin = new(6) }; var status = Make.Text("Elige dos carpetas y pulsa Comparar", 12.5, dim: true);
        Button toRight = null!, toLeft = null!;
        void Fill()
        {
            list.ItemsSource = items.Where(i => i.State != CompareState.Same || same.IsChecked == true).Take(5000).Select(i =>
            {
                var (glyph, text, color) = i.State switch { CompareState.OnlyLeft => ("\uE72A", "Solo a la izquierda", "#4C93D9"), CompareState.OnlyRight => ("\uE72B", "Solo a la derecha", "#D9A441"), CompareState.Different => ("\uE7BA", "Distintos", "#D9685B"), _ => ("\uE73E", "Iguales", "#4FAF8B") };
                var g = Make.Glyph(glyph, 12); g.Foreground = new System.Windows.Media.SolidColorBrush(Theme.Parse(color)); g.Width = 26;
                string Side(FileEntry? e) => e is null ? "—" : $"{Format.Size(e.Size)} · {e.Modified:dd/MM/yy HH:mm}";
                var info = Make.Text($"{text}     {Side(i.Left)}   |   {Side(i.Right)}", 12, dim: true); info.Margin = new(12, 0, 0, 0);
                return Make.Sides(Make.Row(4, g, Make.Text(i.Relative)), info);
            }).ToList();
            int C(CompareState s) => items.Count(i => i.State == s);
            status.Text = $"{C(CompareState.OnlyLeft)} solo a la izquierda · {C(CompareState.OnlyRight)} solo a la derecha · {C(CompareState.Different)} distintos · {C(CompareState.Same)} iguales";
            toRight.IsEnabled = C(CompareState.OnlyLeft) > 0; toLeft.IsEnabled = C(CompareState.OnlyRight) > 0;
        }
        async Task Run()
        {
            if (!Directory.Exists(a.Text) || !Directory.Exists(b.Text)) { status.Text = "Alguna de las dos carpetas no existe."; return; }
            cts.Cancel(); cts = new(); status.Text = "Comparando…";
            try { items = await FolderCompare.RunAsync(a.Text, b.Text, hash.IsChecked == true, cts.Token); Fill(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { status.Text = ex.Message; }
        }
        async Task CopyMissing(CompareState state, string from, string to)
        {
            var files = items.Where(i => i.State == state).Select(i => i.Relative).ToList();
            if (!Dialogs.Confirm(this, "Copiar los que faltan", $"Se copiarán {files.Count} archivos a:\n{to}\n\nNo se borra ni se reemplaza nada.", "Copiar")) return;
            foreach (var g in files.GroupBy(f => Path.GetDirectoryName(f)!)) { var dest = Path.Combine(to, g.Key); Directory.CreateDirectory(dest); await ShellOps.CopyAsync(g.Select(f => Path.Combine(from, f)), dest); }
            await Run();
        }
        toRight = Make.Button("Copiar los que faltan →", () => _ = CopyMissing(CompareState.OnlyLeft, a.Text, b.Text)); toLeft = Make.Button("← Copiar los que faltan", () => _ = CopyMissing(CompareState.OnlyRight, b.Text, a.Text));
        toRight.IsEnabled = toLeft.IsEnabled = false; same.Click += (_, _) => Fill();
        var paths = new Grid { ColumnDefinitions = { new(), new() { Width = new(16) }, new() } }; var pb = Pick(b); Grid.SetColumn(pb, 2); paths.Children.Add(Pick(a)); paths.Children.Add(pb);
        var options = Make.Sides(Make.Row(24, hash, same), Make.Button("Comparar", () => _ = Run(), "Primary")); options.Margin = new(0, 12, 0, 12);
        var foot = Make.Sides(status, Make.Row(8, toLeft, toRight)); foot.Margin = new(0, 12, 0, 0);
        var grid = Make.Rows((Make.Auto, paths), (Make.Auto, options), (Make.Star, Make.Card(list, new(2))), (Make.Auto, foot)); grid.Margin = new(20, 4, 20, 20);
        Content = grid;
        Closed += (_, _) => cts.Cancel();
        Loaded += (_, _) => { if (left.Length > 0 && right.Length > 0) _ = Run(); };
    }
}
