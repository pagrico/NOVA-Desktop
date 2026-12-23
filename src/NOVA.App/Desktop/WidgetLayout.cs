using System.Drawing;
using Nova.App.Shell;
using Nova.Core;
using Screen = System.Windows.Forms.Screen;

namespace Nova.App.Desktop;

/// <summary>Lleva las casillas de <see cref="WidgetGrid"/> a píxeles de cada monitor, y aparta los widgets que se pisen.</summary>
static class WidgetLayout
{
    static List<WidgetSettings> All => App.Settings.Look.Widgets;
    static Cells Of(WidgetSettings s) => new(s.Col, s.Row, s.Cols, s.Rows);
    static void Set(WidgetSettings s, Cells c) => (s.Col, s.Row, s.Cols, s.Rows) = (c.Col, c.Row, c.Cols, c.Rows);
    static IEnumerable<Cells> Others(WidgetSettings s) => All.Where(o => o != s && o.Enabled && o.Cols > 0 && o.Monitor == s.Monitor).Select(Of);

    static (Rectangle Area, double Dpi, int Cols, int Rows, double X, double Y) Grid(int monitor)
    {
        var screens = Screen.AllScreens; var screen = monitor < screens.Length ? screens[monitor] : Screen.PrimaryScreen!; double dpi = Native.DpiOf(screen); var a = screen.WorkingArea;
        int Room(DockEdge e) => (int)(DockRoom(screen, e) * dpi); int top = Room(DockEdge.Top) + (App.Settings.ModeBar && screen.Primary ? (int)(ModeBar.Room * dpi) : 0);
        var area = Rectangle.FromLTRB(a.Left + Room(DockEdge.Left), a.Top + top, a.Right - Room(DockEdge.Right), a.Bottom - Room(DockEdge.Bottom));
        var (cols, x) = WidgetGrid.Axis(area.Width / dpi); var (rows, y) = WidgetGrid.Axis(area.Height / dpi);
        return (area, dpi, cols, rows, x, y);
    }

    /// <summary>Lo que ocupa el dock en ese borde, para no ponerle nada debajo.</summary>
    public static double DockRoom(Screen screen, DockEdge edge)
    {
        var d = App.Settings.Look.Dock; var screens = Screen.AllScreens;
        return d.Enabled && d.Hide != DockHide.Always && d.Edge == edge && screen.DeviceName == (d.Monitor < screens.Length ? screens[d.Monitor] : Screen.PrimaryScreen!).DeviceName ? d.IconSize + d.Margin + 22 : 0;
    }

    public static Rectangle Pixels(WidgetSettings s)
    {
        var g = Grid(s.Monitor); var c = WidgetGrid.Clamp(Of(s), g.Cols, g.Rows);
        return new((int)(g.Area.Left + (g.X + c.Col * WidgetGrid.Step) * g.Dpi), (int)(g.Area.Top + (g.Y + c.Row * WidgetGrid.Step) * g.Dpi), (int)(WidgetGrid.Length(c.Cols) * g.Dpi), (int)(WidgetGrid.Length(c.Rows) * g.Dpi));
    }

    /// <summary>Casilla que corresponde a una ventana que se está arrastrando.</summary>
    public static void MoveTo(WidgetSettings s, Rectangle window)
    {
        var screen = Screen.FromPoint(new(window.Left + window.Width / 2, window.Top + window.Height / 2)); s.Monitor = Math.Max(0, Array.FindIndex(Screen.AllScreens, x => x.DeviceName == screen.DeviceName));
        var g = Grid(s.Monitor);
        Set(s, WidgetGrid.Clamp(Of(s) with { Col = WidgetGrid.At((window.Left - g.Area.Left) / g.Dpi, g.X), Row = WidgetGrid.At((window.Top - g.Area.Top) / g.Dpi, g.Y) }, g.Cols, g.Rows));
    }

    public static bool Resize(WidgetSettings s, int cols, int rows)
    {
        var g = Grid(s.Monitor); var c = WidgetGrid.Clamp(Of(s) with { Cols = Math.Max(s.Type is "web" or "screens" ? 1 : 2, cols), Rows = Math.Max(1, rows) }, g.Cols, g.Rows);
        if (c == Of(s)) return false;
        Set(s, c); return true;
    }

    /// <summary>El widget que se acaba de mover manda; los que pise se apartan al hueco más cercano.</summary>
    public static void Settle(WidgetSettings moved)
    {
        var g = Grid(moved.Monitor);
        foreach (var o in All.Where(o => o != moved && o.Enabled && o.Cols > 0 && o.Monitor == moved.Monitor && Of(o).Overlaps(Of(moved))).ToList()) Set(o, WidgetGrid.Nearest(Of(o), [.. Others(o)], g.Cols, g.Rows));
        App.SaveSettings(); App.PlaceWidgets();
    }

    public static void Arrange(WidgetSide side) { Arrange([.. All.Where(w => w.Enabled)], side); App.SaveSettings(); App.PlaceWidgets(); }
    static void Arrange(List<WidgetSettings> widgets, WidgetSide side)
    {
        foreach (var group in widgets.GroupBy(w => w.Monitor))
        {
            var g = Grid(group.Key); var list = group.ToList(); var cells = WidgetGrid.Arrange([.. list.Select(w => (w.Cols, w.Rows))], side, g.Cols, g.Rows);
            for (int i = 0; i < list.Count; i++) Set(list[i], cells[i]);
        }
    }

    /// <summary>Un widget que vuelve a mostrarse busca hueco si otro ocupa ya su sitio.</summary>
    public static void Fit(WidgetSettings s) { if (s.Cols == 0) return; var g = Grid(s.Monitor); Set(s, WidgetGrid.Nearest(Of(s), [.. Others(s)], g.Cols, g.Rows)); }

    /// <summary>Da casilla a los widgets nuevos y a los guardados por versiones anteriores, que usaban coordenadas sueltas.</summary>
    public static void Prepare()
    {
        var fresh = All.Where(w => w.Enabled && w.Cols == 0).ToList(); if (fresh.Count == 0) return;
        bool none = All.All(w => !w.Enabled || w.Cols == 0) && fresh.All(w => double.IsNaN(w.X)); int primary = Math.Max(0, Array.FindIndex(Screen.AllScreens, s => s.Primary));
        foreach (var w in fresh.OrderBy(w => w.Y))
        {
            if (Widgets.All.FirstOrDefault(k => k.Type == w.Type) is not { } kind) continue;
            double scale = Math.Clamp(w.Scale, 0.6, 2.5); var size = new Cells(0, 0, Math.Max(2, (int)Math.Round(kind.Cols * scale)), Math.Max(1, (int)Math.Round(kind.Rows * scale)));
            if (double.IsNaN(w.X) || double.IsNaN(w.Y)) { w.Monitor = primary; size = size with { Col = int.MaxValue }; Set(w, size); }
            else { Set(w, size); MoveTo(w, new((int)w.X, (int)w.Y, 270, 150)); }
            var g = Grid(w.Monitor); Set(w, WidgetGrid.Nearest(Of(w), [.. Others(w)], g.Cols, g.Rows));
        }
        if (none) Arrange(fresh, WidgetSide.Right);
        App.SaveSettings();
    }
}
