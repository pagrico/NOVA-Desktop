using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core.Tools;

namespace Nova.App.Tools;

/// <summary>Renombrado en lote con vista previa en vivo.</summary>
public sealed class RenameWindow : NovaWindow
{
    public RenameWindow(Window owner, IReadOnlyList<string> paths) : base($"Renombrar {paths.Count} elementos", 900, 620, owner)
    {
        var plan = new List<RenameStep>();
        var form = new StackPanel { Width = 270, Margin = new(20, 4, 20, 20) };
        var list = new ListBox();
        var status = Make.Text("", 12.5, dim: true);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        void Later() { timer.Stop(); timer.Start(); }
        TextBox Field(string label, string hint = "")
        {
            var l = Make.Text(label, 12, dim: true); l.Margin = new(0, 12, 0, 5);
            var t = new TextBox { Tag = hint }; AutomationProperties.SetName(t, label); t.TextChanged += (_, _) => Later();
            form.Children.Add(l); form.Children.Add(t);
            return t;
        }
        var find = Field("Buscar"); var replace = Field("Reemplazar por");
        var regex = new CheckBox { Content = "Expresión regular", Margin = new(0, 10, 0, 0) }; regex.Click += (_, _) => Later(); form.Children.Add(regex);
        var pattern = Field("Nombre nuevo", "{fecha} {nombre} {n:000}"); pattern.ToolTip = "{n} número · {n:000} con ceros · {nombre} nombre actual · {fecha} fecha del archivo";
        var prefix = Field("Añadir delante"); var suffix = Field("Añadir detrás"); var ext = Field("Cambiar extensión", "jpg");
        var casing = new ComboBox { ItemsSource = new[] { "Mayúsculas: sin cambios", "todo en minúsculas", "TODO EN MAYÚSCULAS", "Cada Palabra" }, SelectedIndex = 0, Margin = new(0, 14, 0, 0) };
        AutomationProperties.SetName(casing, "Mayúsculas"); casing.SelectionChanged += (_, _) => Later(); form.Children.Add(casing);

        Button apply = null!;
        void Update()
        {
            timer.Stop();
            try { plan = BatchRename.Plan(paths, new(find.Text, replace.Text, regex.IsChecked == true, prefix.Text, suffix.Text, ext.Text, (CaseChange)casing.SelectedIndex, pattern.Text)); }
            catch (Exception ex) when (ex is RegexParseException or RegexMatchTimeoutException) { status.Text = "La expresión regular no es válida."; apply.IsEnabled = false; return; }
            list.ItemsSource = plan.Take(1000).Select(s =>
            {
                var to = Make.Text(s.Error ?? s.ToName, 13); if (s.Error is not null) to.Foreground = System.Windows.Media.Brushes.IndianRed; else if (s.Changes) to.Res(TextBlock.ForegroundProperty, "Accent");
                var g = new Grid { ColumnDefinitions = { new(), new() { Width = new(30) }, new() } };
                var arrow = Make.Glyph("\uE72A", 11, "Dim"); Grid.SetColumn(arrow, 1); Grid.SetColumn(to, 2);
                g.Children.Add(Make.Text(s.FromName, 13, dim: true)); g.Children.Add(arrow); g.Children.Add(to);
                return g;
            }).ToList();
            int changes = plan.Count(s => s.Changes), errors = plan.Count(s => s.Error is not null);
            status.Text = errors > 0 ? $"{errors} conflictos por resolver" : $"{changes} cambiarán de nombre";
            apply.IsEnabled = errors == 0 && changes > 0;
        }
        apply = Make.Button("Renombrar", () =>
        {
            try { BatchRename.Apply(plan); ShellOps.PushRename(plan.Where(s => s.Changes).Select(s => (s.From, s.To))); Close(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.Error(this, "No se ha renombrado nada", ex.Message); }
        }, "Primary");
        timer.Tick += (_, _) => Update();
        var foot = Make.Sides(status, Make.Row(8, Make.Button("Cancelar", Close), apply)); foot.Margin = new(4, 12, 0, 0);
        var right = Make.Rows((Make.Star, Make.Card(list, new(6))), (Make.Auto, foot)); right.Margin = new(0, 4, 20, 20);
        var body = new DockPanel(); var scroll = Make.Scroll(form); DockPanel.SetDock(scroll, Dock.Left); body.Children.Add(scroll); body.Children.Add(right);
        Content = body;
        Update();
        Loaded += (_, _) => find.Focus();
    }
}
