using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core.Files;
using Nova.Core.Tools;

namespace Nova.App.Tools;

/// <summary>Mapa del espacio: el tamaño de cada rectángulo es lo que ocupa.</summary>
public sealed class SpaceWindow : NovaWindow
{
    readonly CancellationTokenSource cts = new();

    public SpaceWindow(string folder) : base("Análisis de espacio", 1080, 720)
    {
        var path = new Stack<SizeNode>();
        var map = new TreeMap { Margin = new(20, 0, 12, 20) };
        var title = Make.Text("Calculando…", 18, bold: true); var detail = Make.Text(folder, 12.5, dim: true);
        var list = new ListBox { Width = 300, Margin = new(0, 0, 14, 14) };
        var busy = new ProgressBar { IsIndeterminate = true, Margin = new(20, 0, 20, 10) };
        Button up = null!;
        void Show(SizeNode n)
        {
            title.Text = $"{n.Name} · {Format.Size(n.Size)}"; detail.Text = $"{n.Path}   ·   {n.Files:N0} archivos";
            up.IsEnabled = path.Count > 1;
            map.Node = n;
            list.ItemsSource = n.Children.Take(200).Select(c =>
            {
                var name = Make.Row(8, Make.Glyph(c.IsFolder ? "\uE8B7" : "\uE8A5", 13, "Accent"), Make.Text(c.Name)); name.Children[1].SetValue(MaxWidthProperty, 170d);
                return new ListBoxItem { Tag = c, ToolTip = c.Path, Content = Make.Column(5, Make.Sides(name, Make.Text(Format.Size(c.Size), 12, dim: true)), new ProgressBar { Value = 100.0 * c.Size / Math.Max(1, n.Size), Height = 3 }) };
            }).ToList();
        }
        void Open(SizeNode n) { if (n.IsFolder && n.Children.Count > 0) { path.Push(n); Show(n); } else App.OpenFiles(n.Path); }
        up = Make.Icon("\uE74A", "Subir", () => { path.Pop(); Show(path.Peek()); }); up.IsEnabled = false;
        ContextMenu For(SizeNode n) => Make.Menu(Make.Item("Abrir en NOVA Files", () => App.OpenFiles(n.Path), "\uE838"), Make.Item("Enviar a la papelera", async () => { await ShellOps.DeleteAsync([n.Path], false); detail.Text = "Vuelve a analizar para ver el espacio actualizado"; }, "\uE74D"));
        map.Clicked += Open; map.MenuFor = For;
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is ListBoxItem { Tag: SizeNode n }) Open(n); };
        list.PreviewMouseRightButtonUp += (_, _) => { if (list.SelectedItem is ListBoxItem { Tag: SizeNode n }) { var m = For(n); m.IsOpen = true; } };
        var head = Make.Row(12, up, Make.Column(2, title, detail)); head.Margin = new(16, 0, 20, 14);
        var body = new DockPanel(); DockPanel.SetDock(list, Dock.Right); body.Children.Add(list); body.Children.Add(map);
        Content = Make.Rows((Make.Auto, head), (Make.Auto, busy), (Make.Star, body));
        Closed += (_, _) => cts.Cancel();
        Loaded += async (_, _) =>
        {
            try
            {
                var root = await SpaceAnalyzer.AnalyzeAsync(folder, new Progress<long>(b => { if (path.Count == 0) title.Text = $"Calculando… {Format.Size(b)}"; }), cts.Token);
                busy.Visibility = Visibility.Collapsed; path.Push(root); Show(root);
            }
            catch (OperationCanceledException) { }
        };
    }

    sealed class TreeMap : FrameworkElement
    {
        readonly List<(Rect Area, SizeNode Node)> cells = [];
        SizeNode? hover;
        public event Action<SizeNode>? Clicked;
        public Func<SizeNode, ContextMenu>? MenuFor;
        public SizeNode? Node { get; set { field = value; hover = null; InvalidateVisual(); } }
        public TreeMap() => ClipToBounds = true;

        // Un tono por tipo de archivo; carpetas en el color de acento.
        static Color ColorOf(SizeNode n) => n.IsFolder ? ((SolidColorBrush)Application.Current.Resources["Accent"]).Color : Theme.Parse(FileKinds.Of(n.Name) switch
        {
            FileKind.Video => "#D9685B", FileKind.Image => "#D9A441", FileKind.Audio => "#B06BD9", FileKind.Archive => "#4FAF8B", FileKind.App => "#4C93D9", FileKind.Document => "#7BA05B", FileKind.Code => "#4FB3BF", _ => "#7A8194",
        });

        protected override void OnRender(DrawingContext dc)
        {
            cells.Clear();
            dc.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
            if (Node is null || Node.Size == 0) return;
            Layout(Node.Children.Where(c => c.Size > 0).Take(150).ToList(), new(RenderSize), cells);
            var type = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (var (area, n) in cells)
            {
                var r = area; if (r.Width < 3 || r.Height < 3) continue; r.Inflate(-1.5, -1.5);
                var c = ColorOf(n); c.A = (byte)(n == hover ? 255 : 205);
                dc.DrawRoundedRectangle(new SolidColorBrush(c), null, r, 6, 6);
                if (n.IsFolder && r is { Width: > 90, Height: > 70 })
                {
                    var inner = new List<(Rect, SizeNode)>();
                    Layout(n.Children.Where(x => x.Size > 0).Take(40).ToList(), new(r.X + 5, r.Y + 40, r.Width - 10, r.Height - 45), inner);
                    foreach (var (a, _) in inner) { var q = a; if (q.Width < 3 || q.Height < 3) continue; q.Inflate(-1, -1); dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(34, 0, 0, 0)), null, q, 3, 3); }
                }
                if (r is not { Width: > 54, Height: > 24 }) continue;
                FormattedText T(string s, double size, byte alpha) => new(s, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, type, size, new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255)), dpi) { MaxTextWidth = r.Width - 14, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(T(n.Name, 12.5, 255), new(r.X + 8, r.Y + 5));
                if (r.Height > 40) dc.DrawText(T(Format.Size(n.Size), 11, 200), new(r.X + 8, r.Y + 22));
            }
        }

        /// <summary>Treemap «squarified»: rectángulos lo más cuadrados posible para poder compararlos.</summary>
        static void Layout(List<SizeNode> nodes, Rect area, List<(Rect, SizeNode)> output)
        {
            double total = nodes.Sum(n => (double)n.Size);
            int i = 0;
            while (i < nodes.Count && area is { Width: > 1, Height: > 1 })
            {
                double side = Math.Min(area.Width, area.Height), scale = area.Width * area.Height / total, sum = 0, worst = double.MaxValue;
                int j = i;
                while (j < nodes.Count)
                {
                    double next = sum + nodes[j].Size * scale, big = nodes[i].Size * scale, small = nodes[j].Size * scale;
                    double ratio = Math.Max(side * side * big / (next * next), next * next / (side * side * small));
                    if (ratio > worst) break;
                    worst = ratio; sum = next; j++;
                }
                bool vertical = area.Width >= area.Height;
                double thick = sum / side, at = 0;
                for (int k = i; k < j; k++)
                {
                    double len = nodes[k].Size * scale / thick;
                    output.Add((vertical ? new Rect(area.X, area.Y + at, thick, len) : new Rect(area.X + at, area.Y, len, thick), nodes[k]));
                    at += len; total -= nodes[k].Size;
                }
                area = vertical ? new(area.X + thick, area.Y, Math.Max(0, area.Width - thick), area.Height) : new(area.X, area.Y + thick, area.Width, Math.Max(0, area.Height - thick));
                i = j;
            }
        }

        SizeNode? At(Point p) => cells.FirstOrDefault(c => c.Area.Contains(p)).Node;
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var n = At(e.GetPosition(this)); if (n == hover) return;
            hover = n; ToolTip = n is null ? null : $"{n.Name}\n{Format.Size(n.Size)} · {n.Files:N0} archivos"; Cursor = n is null ? null : Cursors.Hand; InvalidateVisual();
        }
        protected override void OnMouseLeave(MouseEventArgs e) { hover = null; InvalidateVisual(); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (At(e.GetPosition(this)) is { } n) Clicked?.Invoke(n); }
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (At(e.GetPosition(this)) is { } n && MenuFor is not null) { var m = MenuFor(n); m.IsOpen = true; } }
    }
}
