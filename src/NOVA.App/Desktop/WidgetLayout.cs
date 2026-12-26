using System.Drawing;
using Nova.App.Shell;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Lleva las casillas de <see cref="WidgetGrid"/> a píxeles de cada monitor, y aparta los widgets que se pisen.</summary>
static class WidgetLayout
{
    static List<WidgetSettings> All => App.Settings.Look.Widgets;
    static Dictionary<string, GridSize> Grids => App.Settings.Look.Grids;
    static Cells Of(WidgetSettings s) => new(s.Col, s.Row, s.Cols, s.Rows);
    static void Set(WidgetSettings s, Cells c) => (s.Col, s.Row, s.Cols, s.Rows) = (c.Col, c.Row, c.Cols, c.Rows);
    static IEnumerable<WidgetSettings> On(string screen) => All.Where(w => w.Enabled && w.Cols > 0 && w.Screen == screen);
    static IEnumerable<Cells> Others(WidgetSettings s) => On(s.Screen).Where(o => o != s).Select(Of);

    /// <summary>El sitio que queda para los widgets en un monitor, sin el dock ni la barra de modos.</summary>
    static Rectangle Room(Display d)
    {
        int Taken(DockEdge e) => (int)(DockRoom(d, e) * d.Dpi); var a = d.WorkingArea; int top = Taken(DockEdge.Top) + (App.Settings.ModeBar && d.Primary ? (int)(ModeBar.Room * d.Dpi) : 0);
        return Rectangle.FromLTRB(a.Left + Taken(DockEdge.Left), a.Top + top, a.Right - Taken(DockEdge.Right), a.Bottom - Taken(DockEdge.Bottom));
    }

    /// <summary>Si ese monitor no está conectado, el principal.</summary>
    static (Rectangle Area, double Dpi, GridFit Fit) Grid(string screen)
    {
        var d = Displays.Find(screen) ?? Displays.Primary; var area = Room(d);
        return (area, d.Dpi, WidgetGrid.Fit(area.Width / d.Dpi, area.Height / d.Dpi, Grids.GetValueOrDefault(d.Key)));
    }

    /// <summary>Lo que ocupa el dock en ese borde, para no ponerle nada debajo.</summary>
    public static double DockRoom(Display screen, DockEdge edge)
    {
        var d = App.Settings.Look.Dock;
        return d.Enabled && d.Hide != DockHide.Always && d.Edge == edge && (d.AllScreens || screen.Device == (Displays.Find(d.Screen) ?? Displays.Primary).Device) ? d.IconSize + d.Margin + 22 : 0;
    }

    /// <summary>Dónde va cada widget. Los de un monitor desconectado se enseñan en los huecos del principal, sin guardarlo: al volver a conectarlo regresan a su sitio. El que no tenga hueco no sale.</summary>
    public static Dictionary<WidgetSettings, (Rectangle Bounds, double Zoom)> Places()
    {
        var places = new Dictionary<WidgetSettings, (Rectangle, double)>(); var guests = new List<WidgetSettings>(); var taken = On("").Select(Of).ToList();
        foreach (var group in All.Where(w => w.Enabled && w.Cols > 0).GroupBy(w => w.Screen))
        {
            if (Displays.Find(group.Key) is null) { guests.AddRange(group); continue; }
            var g = Grid(group.Key); foreach (var w in group) places[w] = (Pixels(g, Of(w)), g.Fit.Zoom);
        }
        if (guests.Count == 0) return places;
        var main = Grid("");
        foreach (var w in guests)
        {
            var c = WidgetGrid.Nearest(Of(w), taken, main.Fit.Cols, main.Fit.Rows); if (taken.Any(c.Overlaps)) continue;
            taken.Add(c); places[w] = (Pixels(main, c), main.Fit.Zoom);
        }
        return places;
    }

    static Rectangle Pixels((Rectangle Area, double Dpi, GridFit Fit) g, Cells c)
    {
        var (x, y, w, h) = g.Fit.Place(WidgetGrid.Clamp(c, g.Fit.Cols, g.Fit.Rows));
        return new((int)(g.Area.Left + x * g.Dpi), (int)(g.Area.Top + y * g.Dpi), (int)(w * g.Dpi), (int)(h * g.Dpi));
    }
    /// <summary>Sus casillas, mientras se arrastra o se cambia de tamaño.</summary>
    public static Rectangle Pixels(WidgetSettings s) => Pixels(Grid(s.Screen), Of(s));

    /// <summary>Casilla que corresponde a una ventana que se está arrastrando.</summary>
    public static void MoveTo(WidgetSettings s, Rectangle window)
    {
        s.Screen = Displays.At(new(window.Left + window.Width / 2, window.Top + window.Height / 2)).Key; var (area, dpi, fit) = Grid(s.Screen);
        Set(s, WidgetGrid.Clamp(Of(s) with { Col = WidgetGrid.At((window.Left - area.Left) / dpi, fit.X, fit.StepX), Row = WidgetGrid.At((window.Top - area.Top) / dpi, fit.Y, fit.StepY) }, fit.Cols, fit.Rows));
    }

    /// <summary>Casillas que mide una ventana de ese tamaño en píxeles.</summary>
    public static (int Cols, int Rows) Size(WidgetSettings s, int width, int height)
    {
        var (_, dpi, fit) = Grid(s.Screen); double gap = WidgetGrid.Gap * fit.Zoom; return (WidgetGrid.At(width / dpi, -gap, fit.StepX), WidgetGrid.At(height / dpi, -gap, fit.StepY));
    }

    public static bool Resize(WidgetSettings s, int cols, int rows)
    {
        var fit = Grid(s.Screen).Fit; var c = WidgetGrid.Clamp(Of(s) with { Cols = Math.Max(s.Type is "web" or "screens" ? 1 : 2, cols), Rows = Math.Max(1, rows) }, fit.Cols, fit.Rows);
        if (c == Of(s)) return false;
        Set(s, c); return true;
    }

    /// <summary>El widget que se acaba de mover manda; los que pise se apartan al hueco más cercano.</summary>
    public static void Settle(WidgetSettings moved)
    {
        var fit = Grid(moved.Screen).Fit;
        foreach (var o in On(moved.Screen).Where(o => o != moved && Of(o).Overlaps(Of(moved))).ToList()) Set(o, WidgetGrid.Nearest(Of(o), [.. Others(o)], fit.Cols, fit.Rows));
        App.SaveSettings(); App.PlaceWidgets();
    }

    /// <summary>Vuelve a colocarlos todos y, de paso, con las casillas a su tamaño normal en la pantalla de ahora.</summary>
    public static void Arrange(WidgetSide side) { Arrange([.. All.Where(w => w.Enabled)], side); App.SaveSettings(); App.PlaceWidgets(); }
    static void Arrange(List<WidgetSettings> widgets, WidgetSide side)
    {
        foreach (var group in widgets.GroupBy(w => w.Screen).Where(g => Displays.Find(g.Key) is not null))
        {
            Grids.Remove(group.Key); var fit = Grid(group.Key).Fit; var list = group.ToList(); var cells = WidgetGrid.Arrange([.. list.Select(w => (w.Cols, w.Rows))], side, fit.Cols, fit.Rows);
            for (int i = 0; i < list.Count; i++) Set(list[i], cells[i]);
        }
    }

    /// <summary>Un widget que vuelve a mostrarse busca hueco si otro ocupa ya su sitio.</summary>
    public static void Fit(WidgetSettings s) { if (s.Cols == 0) return; var fit = Grid(s.Screen).Fit; Set(s, WidgetGrid.Nearest(Of(s), [.. Others(s)], fit.Cols, fit.Rows)); }

    /// <summary>Pasa a identificadores los monitores guardados por número. Si ese monitor no está conectado se deja para cuando vuelva.</summary>
    public static void Upgrade()
    {
        var look = App.Settings.Look; var screens = Displays.All; if (look.Dock.Monitor == 0 && All.All(w => w.Monitor == 0)) return;
        if (look.Dock.Monitor > 0 && look.Dock.Monitor < screens.Count) (look.Dock.Screen, look.Dock.Monitor) = (screens[look.Dock.Monitor].Key, 0);
        foreach (var w in All.Where(w => w.Monitor > 0 && w.Monitor < screens.Count)) (w.Screen, w.Monitor) = (screens[w.Monitor].Key, 0);
    }

    /// <summary>Recuerda las casillas con las que se hace el diseño de cada monitor: las que caben, o las que ya ocupan los widgets si son más.</summary>
    public static void Pin()
    {
        foreach (var d in Displays.All)
        {
            if (Grids.ContainsKey(d.Key) || !On(d.Key).Any()) continue;
            var fit = Grid(d.Key).Fit; Grids[d.Key] = new() { Cols = Math.Max(fit.Cols, On(d.Key).Max(w => w.Col + w.Cols)), Rows = Math.Max(fit.Rows, On(d.Key).Max(w => w.Row + w.Rows)) }; App.SaveSettings();
        }
    }

    /// <summary>Da casilla a los widgets nuevos y a los guardados por versiones anteriores, que usaban coordenadas sueltas.</summary>
    public static void Prepare()
    {
        Pin();
        var fresh = All.Where(w => w.Enabled && w.Cols == 0).ToList(); if (fresh.Count == 0) return;
        bool none = All.All(w => !w.Enabled || w.Cols == 0) && fresh.All(w => double.IsNaN(w.X));
        foreach (var w in fresh.OrderBy(w => w.Y))
        {
            if (Widgets.All.FirstOrDefault(k => k.Type == w.Type) is not { } kind) continue;
            double scale = Math.Clamp(w.Scale, 0.6, 2.5); var size = new Cells(0, 0, Math.Max(2, (int)Math.Round(kind.Cols * scale)), Math.Max(1, (int)Math.Round(kind.Rows * scale)));
            if (double.IsNaN(w.X) || double.IsNaN(w.Y)) { w.Screen = ""; size = size with { Col = int.MaxValue }; Set(w, size); }
            else { Set(w, size); MoveTo(w, new((int)w.X, (int)w.Y, 270, 150)); }
            var fit = Grid(w.Screen).Fit; Set(w, WidgetGrid.Nearest(Of(w), [.. Others(w)], fit.Cols, fit.Rows));
        }
        if (none) Arrange(fresh, WidgetSide.Right);
        App.SaveSettings();
    }
}
