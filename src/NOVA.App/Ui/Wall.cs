using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Nova.App.Ui;

interface IScrolls { double Offset { get; set; } }

/// <summary>Cuadrícula con títulos entre medias que solo dibuja lo que se ve: carátulas, fotos por meses…</summary>
sealed class Wall<T> : ContentControl, IScrolls
{
    readonly double width, height; readonly Func<T, FrameworkElement> cell; readonly LazyList<object> list; IReadOnlyList<(UIElement? Title, IReadOnlyList<T> Items)> sections = []; int columns;

    /// <param name="width">Ancho mínimo de cada pieza; se reparten lo que sobre.</param>
    public Wall(double width, double height, Func<T, FrameworkElement> cell)
    {
        (this.width, this.height, this.cell) = (width, height, cell); Focusable = false; list = new(Row) { Focusable = false, Background = Brushes.Transparent }; KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Contained);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel); list.ItemContainerStyle = Bare(); Content = list; SizeChanged += (_, _) => { if (Columns != columns) Draw(); };
    }
    /// <summary>Filas sin fondo ni foco: lo que se elige es cada pieza.</summary>
    static Style Bare()
    {
        var b = new FrameworkElementFactory(typeof(ContentPresenter)); return new(typeof(ListBoxItem)) { Setters = { new Setter(FocusableProperty, false), new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch), new Setter(TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = b }) } };
    }
    ScrollViewer? Viewer => VisualTreeHelper.GetChildrenCount(list) > 0 ? Find(list) : null;
    static ScrollViewer? Find(DependencyObject o) { if (o is ScrollViewer s) return s; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Find(VisualTreeHelper.GetChild(o, i)) is { } f) return f; return null; }
    public IReadOnlyList<T> All => [.. sections.SelectMany(s => s.Items)];
    /// <summary>Por dónde va, para volver al mismo sitio.</summary>
    public double Offset { get => Viewer?.VerticalOffset ?? 0; set => start = value; } double start;
    int Columns => Math.Max(1, (int)((ActualWidth - 14) / width));

    public void Show(params IEnumerable<(UIElement? Title, IReadOnlyList<T> Items)> all) { sections = [.. all.Where(s => s.Items.Count > 0 || s.Title is not null)]; if (ActualWidth > 0) Draw(); }

    void Draw()
    {
        double keep = start > 0 ? start : Offset; start = 0; columns = Columns; var rows = new List<object>();
        foreach (var (title, items) in sections) { if (title is not null) rows.Add(title); var all = items as T[] ?? [.. items]; for (int i = 0; i < items.Count; i += columns) rows.Add(new ArraySegment<T>(all, i, Math.Min(columns, items.Count - i))); }
        list.ItemsSource = rows; if (keep > 0) Dispatcher.BeginInvoke(() => Viewer?.ScrollToVerticalOffset(keep), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    UIElement Row(object row)
    {
        if (row is UIElement title) { if (VisualTreeHelper.GetParent(title) is ContentPresenter old) old.Content = null; return title; }
        var g = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, Height = height }; foreach (var i in (ArraySegment<T>)row) g.Children.Add(cell(i)); return g;
    }
}
