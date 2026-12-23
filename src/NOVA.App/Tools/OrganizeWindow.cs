using System.IO;
using System.Windows;
using System.Windows.Controls;
using Nova.App.Ui;
using Nova.Core.Tools;

namespace Nova.App.Tools;

/// <summary>Enseña qué se movería y adónde antes de tocar nada; después se puede deshacer.</summary>
public sealed class OrganizeWindow : NovaWindow
{
    public OrganizeWindow(Window? owner, string folder) : base("Ordenar carpeta", 720, 600, owner)
    {
        var plan = Organizer.Plan(folder, App.Settings.Rules);
        var list = new StackPanel();
        foreach (var g in plan.GroupBy(s => Path.GetDirectoryName(s.To)!).OrderByDescending(g => g.Count()))
        {
            var names = Make.Text(string.Join(", ", g.Take(6).Select(s => Path.GetFileName(s.From))) + (g.Count() > 6 ? $" y {g.Count() - 6} más" : ""), 12.5, dim: true, wrap: true); names.Margin = new(0, 6, 0, 0);
            var card = Make.Card(Make.Column(0, Make.Sides(Make.Row(10, Make.Glyph("\uE8B7", 15, "Accent"), Make.Text(Path.GetFileName(g.Key), 14, bold: true)), Make.Text(g.Count() == 1 ? "1 archivo" : $"{g.Count()} archivos", 12.5, dim: true)), names));
            card.Margin = new(0, 0, 0, 10); card.ToolTip = g.Key; list.Children.Add(card);
        }
        if (plan.Count == 0) list.Children.Add(Make.Text("Aquí no hay archivos sueltos que ordenar.", 14, dim: true));
        var apply = Make.Button("Ordenar", () =>
        {
            var (moved, errors) = Organizer.Apply(plan);
            if (errors.Count > 0) Dialogs.Error(this, "Algunos archivos no se movieron", string.Join("\n", errors.Take(8)));
            App.Notify("Carpeta ordenada", $"{moved.Count} archivos en su sitio. Puedes deshacerlo desde esta misma ventana.");
            Close();
        }, "Primary");
        apply.IsEnabled = plan.Count > 0;
        var undo = Make.Button("Deshacer la última vez", () =>
        {
            var (n, errors) = Organizer.UndoLast();
            Dialogs.Error(this, "Deshecho", $"{n} archivos han vuelto a su sitio." + (errors.Count > 0 ? "\n\n" + string.Join("\n", errors.Take(8)) : ""));
            Close();
        }, "", "\uE7A7");
        undo.IsEnabled = Organizer.CanUndo;
        var intro = Make.Text($"{folder}\nLas carpetas y los accesos directos se quedan como están. Nada se borra ni se reemplaza.", 12.5, dim: true, wrap: true); intro.Margin = new(0, 0, 0, 14);
        var foot = Make.Sides(undo, Make.Row(8, Make.Button("Cancelar", Close), apply)); foot.Margin = new(0, 12, 0, 0); foot.LastChildFill = false; DockPanel.SetDock(undo, Dock.Left);
        var grid = Make.Rows((Make.Auto, intro), (Make.Star, Make.Scroll(list)), (Make.Auto, foot)); grid.Margin = new(20, 4, 20, 20);
        Content = grid;
    }
}
