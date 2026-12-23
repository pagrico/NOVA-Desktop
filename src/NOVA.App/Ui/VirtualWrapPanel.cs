using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Nova.App.Ui;

/// <summary>Cuadrícula virtualizada: WPF no trae ninguna y sin ella una carpeta con miles de fotos crearía miles de controles.</summary>
public sealed class VirtualWrapPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty ItemWidthProperty = DependencyProperty.Register(nameof(ItemWidth), typeof(double), typeof(VirtualWrapPanel), new FrameworkPropertyMetadata(110d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ItemHeightProperty = DependencyProperty.Register(nameof(ItemHeight), typeof(double), typeof(VirtualWrapPanel), new FrameworkPropertyMetadata(120d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double ItemWidth { get => (double)GetValue(ItemWidthProperty); set => SetValue(ItemWidthProperty, value); }
    public double ItemHeight { get => (double)GetValue(ItemHeightProperty); set => SetValue(ItemHeightProperty, value); }

    Size extent, viewport; double offset; int columns = 1;
    int Count => ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 800 : available.Width, height = double.IsInfinity(available.Height) ? 600 : available.Height;
        int count = Count;
        columns = Math.Max(1, (int)(width / ItemWidth));
        extent = new(width, Math.Ceiling((double)count / columns) * ItemHeight);
        viewport = new(width, height);
        offset = Math.Clamp(offset, 0, Math.Max(0, extent.Height - viewport.Height));
        ScrollOwner?.InvalidateScrollInfo();

        // Una fila de margen a cada lado: las flechas del teclado necesitan que la siguiente ya exista.
        int first = Math.Max(0, ((int)(offset / ItemHeight) - 1) * columns);
        int last = Math.Min(count - 1, ((int)((offset + height) / ItemHeight) + 2) * columns - 1);
        var children = InternalChildren; // leerlo antes que el generador es obligatorio en WPF
        var generator = ItemContainerGenerator;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var pos = new GeneratorPosition(i, 0);
            int index = generator.IndexFromGeneratorPosition(pos);
            if (index >= first && index <= last || children[i].IsKeyboardFocusWithin) continue;
            generator.Remove(pos, 1);
            RemoveInternalChildRange(i, 1);
        }
        var cell = new Size(width / columns, ItemHeight);
        if (last >= first)
        {
            var start = generator.GeneratorPositionFromIndex(first);
            int at = start.Offset == 0 ? start.Index : start.Index + 1;
            using (generator.StartAt(start, GeneratorDirection.Forward, true))
                for (int i = first; i <= last; i++, at++)
                {
                    var child = (UIElement)generator.GenerateNext(out bool isNew);
                    if (isNew) { if (at >= children.Count) AddInternalChild(child); else InsertInternalChild(at, child); generator.PrepareItemContainer(child); }
                }
        }
        foreach (UIElement c in children) c.Measure(cell);
        return new(width, double.IsInfinity(available.Height) ? extent.Height : height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double w = final.Width / columns;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int index = ItemContainerGenerator.IndexFromGeneratorPosition(new(i, 0));
            InternalChildren[i].Arrange(new(index % columns * w, index / columns * ItemHeight - offset, w, ItemHeight));
        }
        return final;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs e)
    {
        if (e.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace or NotifyCollectionChangedAction.Move) RemoveInternalChildRange(e.Position.Index, e.ItemUICount);
        base.OnItemsChanged(sender, e);
    }

    protected override void BringIndexIntoView(int index)
    {
        double top = index / columns * ItemHeight;
        if (top < offset) SetVerticalOffset(top); else if (top + ItemHeight > offset + viewport.Height) SetVerticalOffset(top + ItemHeight - viewport.Height);
        UpdateLayout();
    }

    public void SetVerticalOffset(double y)
    {
        y = Math.Clamp(y, 0, Math.Max(0, extent.Height - viewport.Height));
        if (Math.Abs(y - offset) < 0.1) return;
        offset = y;
        InvalidateMeasure();
    }

    public Rect MakeVisible(Visual visual, Rect rect)
    {
        var r = visual.TransformToAncestor(this).TransformBounds(rect);
        if (r.Top < 0) SetVerticalOffset(offset + r.Top); else if (r.Bottom > viewport.Height) SetVerticalOffset(offset + r.Bottom - viewport.Height);
        return rect;
    }

    public ScrollViewer? ScrollOwner { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public double ExtentWidth => extent.Width; public double ExtentHeight => extent.Height; public double ViewportWidth => viewport.Width; public double ViewportHeight => viewport.Height;
    public double HorizontalOffset => 0; public double VerticalOffset => offset;
    public void LineUp() => SetVerticalOffset(offset - 40); public void LineDown() => SetVerticalOffset(offset + 40);
    public void PageUp() => SetVerticalOffset(offset - viewport.Height); public void PageDown() => SetVerticalOffset(offset + viewport.Height);
    public void MouseWheelUp() => SetVerticalOffset(offset - ItemHeight * 0.75); public void MouseWheelDown() => SetVerticalOffset(offset + ItemHeight * 0.75);
    public void LineLeft() { } public void LineRight() { } public void PageLeft() { } public void PageRight() { } public void MouseWheelLeft() { } public void MouseWheelRight() { } public void SetHorizontalOffset(double x) { }
}
