using System.IO;
using System.Windows;
using System.Windows.Controls;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core.Files;
using Nova.Core.Tools;

namespace Nova.App.Tools;

public sealed class DuplicatesWindow : NovaWindow
{
    readonly CancellationTokenSource cts = new();

    public DuplicatesWindow(string folder) : base("Archivos duplicados", 860, 640)
    {
        var checks = new List<(CheckBox Box, string Path, long Size)>();
        var status = Make.Text("Buscando…", 13, dim: true);
        var busy = new ProgressBar { IsIndeterminate = true, Margin = new(20, 0, 20, 10) };
        var list = new StackPanel { Margin = new(20, 0, 20, 10) };
        Button delete = null!;
        void Sum() { long s = checks.Where(c => c.Box.IsChecked == true).Sum(c => c.Size); delete.IsEnabled = s > 0; delete.Content = s > 0 ? $"Enviar a la papelera ({Format.Size(s)})" : "Enviar a la papelera"; }
        delete = Make.Button("Enviar a la papelera", async () =>
        {
            var gone = checks.Where(c => c.Box.IsChecked == true).ToList();
            await ShellOps.DeleteAsync(gone.Select(c => c.Path), permanent: false);
            foreach (var c in gone.Where(c => !File.Exists(c.Path))) { ((UIElement)c.Box.Parent).Visibility = Visibility.Collapsed; checks.Remove(c); }
            Sum();
        }, "Primary");
        delete.IsEnabled = false;
        var auto = Make.Button("Marcar copias, dejar la más antigua", () =>
        {
            foreach (var g in checks.GroupBy(c => (StackPanel)((FrameworkElement)c.Box.Parent).Parent))
            { var keep = g.MinBy(c => File.GetCreationTimeUtc(c.Path)); foreach (var c in g) c.Box.IsChecked = c.Path != keep.Path; }
            Sum();
        });
        auto.IsEnabled = false;
        var foot = Make.Sides(status, Make.Row(8, auto, delete)); foot.Margin = new(20, 10, 20, 20);
        var where = Make.Text(folder, 12.5, dim: true); where.Margin = new(20, 0, 20, 12);
        Content = Make.Rows((Make.Auto, where), (Make.Auto, busy), (Make.Star, Make.Scroll(list)), (Make.Auto, foot));
        Closed += (_, _) => cts.Cancel();
        Loaded += async (_, _) =>
        {
            try
            {
                var groups = await Duplicates.FindAsync(folder, 1024, new Progress<string>(s => status.Text = s), cts.Token);
                busy.Visibility = Visibility.Collapsed;
                status.Text = groups.Count == 0 ? "No hay duplicados. Todo limpio." : $"{groups.Count} grupos · {Format.Size(groups.Sum(g => g.Wasted))} recuperables" + (groups.Count > 300 ? " · se muestran los 300 mayores" : "");
                auto.IsEnabled = groups.Count > 0;
                foreach (var g in groups.Take(300))
                {
                    var box = new StackPanel();
                    var head = Make.Text($"{g.Paths.Count} copias de {Format.Size(g.Size)}", 13, bold: true); head.Margin = new(0, 0, 0, 8); box.Children.Add(head);
                    foreach (var p in g.Paths)
                    {
                        var c = new CheckBox(); System.Windows.Automation.AutomationProperties.SetName(c, p); c.Click += (_, _) => Sum();
                        var name = Make.Text(Path.GetRelativePath(folder, p), 13); name.ToolTip = p; name.Margin = new(6, 0, 0, 0);
                        DockPanel.SetDock(c, Dock.Left);
                        var open = Make.Icon("\uE8DA", "Mostrar en su carpeta", () => App.OpenFiles(p), 13); DockPanel.SetDock(open, Dock.Right);
                        box.Children.Add(new DockPanel { Margin = new(0, 2, 0, 2), Children = { c, open, name } });
                        checks.Add((c, p, g.Size));
                    }
                    var card = Make.Card(box); card.Margin = new(0, 0, 0, 10); list.Children.Add(card);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { busy.Visibility = Visibility.Collapsed; status.Text = ex.Message; }
        };
    }
}
