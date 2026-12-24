using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Nova.App.Ui;

/// <summary>Lista que solo dibuja las filas que se ven: vale para millones.</summary>
sealed class LazyList<T> : ListBox
{
    readonly Func<T, UIElement> row; readonly Func<T, string>? name;
    public LazyList(Func<T, UIElement> row, Func<T, string>? name = null)
    { (this.row, this.name) = (row, name); SetResourceReference(StyleProperty, typeof(ListBox)); VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Item); }
    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    { base.PrepareContainerForItemOverride(element, item); var i = (ListBoxItem)element; i.Content = row((T)item); if (name is not null) AutomationProperties.SetName(i, name((T)item)); }
}
