using System.Drawing;
using Nova.App.Desktop;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.Core;

namespace Nova.App.Arrange;

/// <summary>Coloca ventanas de otros programas. Solo usa lo que haría el usuario con el ratón: moverlas, cambiarles el tamaño o maximizarlas.</summary>
static class WindowManager
{
    static WindowSettings S => App.Settings.Windows;

    /// <summary>Ventana de un perfil que se ha mandado abrir y aún no ha aparecido.</summary>
    sealed record Pending(string Launch, WindowPlace Place, DateTime Until);
    static readonly List<Pending> waiting = [];
    static List<(nint Window, Rectangle Bounds, bool Maximized)> before = [];
    public static bool CanUndo => before.Count > 0;

    public static void Start()
    {
        App.Hub.WindowOpened += h => _ = OnOpened(h);
        App.Hub.WindowMoving += (h, start) => { if (!start) { ZoneOverlay.Release(); if (S.Remember) Remember(h); } else if (S.DragZones && WindowTracker.IsAppWindow(h)) ZoneOverlay.Track(h); };
    }

    // ---------- Medidas ----------

    /// <summary>El sitio para ventanas de un monitor. El dock solo cuenta si nunca se aparta.</summary>
    public static Rectangle Area(Display d)
    {
        var a = d.WorkingArea; if (App.Settings.Look.Dock.Hide != DockHide.Never) return a;
        int Taken(DockEdge e) => (int)(WidgetLayout.DockRoom(d, e) * d.Dpi);
        return Rectangle.FromLTRB(a.Left + Taken(DockEdge.Left), a.Top + Taken(DockEdge.Top), a.Right - Taken(DockEdge.Right), a.Bottom - Taken(DockEdge.Bottom));
    }
    public static Rectangle Pixels(Display d, Zone z) => z.In(Area(d), (int)(S.Gap * d.Dpi));

    /// <summary>Lo que se ve de la ventana, sin el borde invisible que Windows le añade.</summary>
    public static Rectangle Bounds(nint h) => Native.DwmGetWindowAttribute(h, 9, out RECT f, 16) == 0 && f.Width > 0 || Native.GetWindowRect(h, out f) ? Rectangle.FromLTRB(f.Left, f.Top, f.Right, f.Bottom) : default;
    public static Display ScreenOf(nint h) { var b = Bounds(h); return Displays.At(new(b.Left + b.Width / 2, b.Top + b.Height / 2)); }
    static bool Resizable(nint h) => (Native.GetWindowLongPtr(h, -16) & 0x40000) != 0;
    static bool Ignored(string exe) => S.Ignored.Contains(System.IO.Path.GetFileNameWithoutExtension(exe), StringComparer.OrdinalIgnoreCase);

    /// <summary>Las ventanas a la vista, de arriba abajo.</summary>
    public static List<nint> Visible() => [.. WindowTracker.InOrder().Where(h => !Native.IsIconic(h))];

    // ---------- Mover ----------

    /// <summary>En otro hilo: una ventana que no responde haría esperar a quien la mueve.</summary>
    static Task<bool> MoveAsync(nint h, Rectangle to, bool maximize = false, bool raise = false) => Task.Run(() =>
    {
        if (Native.IsIconic(h) || WindowTracker.IsZoomed(h)) Native.ShowWindow(h, 9);
        for (int i = 0; i < 2; i++) // al llegar a un monitor con otra escala Windows le cambia el tamaño: la segunda vez queda bien
        {
            if (!Native.GetWindowRect(h, out var w)) return false;
            var seen = Bounds(h); var goal = Resizable(h) ? to : new(to.Left + (to.Width - seen.Width) / 2, to.Top + (to.Height - seen.Height) / 2, seen.Width, seen.Height);
            if (!Native.SetWindowPos(h, 0, goal.Left - (seen.Left - w.Left), goal.Top - (seen.Top - w.Top), goal.Width + w.Width - seen.Width, goal.Height + w.Height - seen.Height, Native.SWP_NOACTIVATE | (raise ? 0 : Native.SWP_NOZORDER))) return false;
        }
        if (maximize) Native.ShowWindow(h, 3);
        return true;
    });

    static void Note(IEnumerable<nint> windows) => before = [.. windows.Select(h => (h, Bounds(h), WindowTracker.IsZoomed(h)))];

    /// <summary>Deja las ventanas como estaban antes de la última colocación.</summary>
    public static async Task UndoAsync() { var old = before; before = []; foreach (var (h, bounds, max) in old) await MoveAsync(h, bounds, max); }

    public static async Task PlaceAsync(nint h, Display screen, WindowLayout layout, int zone)
    {
        S.Active[screen.Key] = layout.Name; App.SaveSettings(); Note([h]);
        if (await MoveAsync(h, Pixels(screen, layout.Zones[zone]))) { Remember(h); return; }
        App.Notify("No se ha podido mover", "Esa ventana se ejecuta con más permisos que NOVA. Windows solo te deja moverla a ti.");
    }

    /// <summary>Reparte las ventanas a la vista de un monitor entre las zonas: la de más arriba, a la primera. Las que sobren se quedan detrás, como estaban.</summary>
    /// <param name="also">Una ventana de otro monitor que debe ir la primera.</param>
    /// <returns>Cuántas se han colocado y cuántas no se dejan.</returns>
    public static async Task<(int Done, int Refused)> ArrangeAsync(Display screen, WindowLayout layout, nint also = 0)
    {
        S.Active[screen.Key] = layout.Name; App.SaveSettings();
        var windows = Visible().Where(h => h != also && ScreenOf(h).Device == screen.Device && WindowTracker.Identify(h) is { } a && a.Launch != "nova:windows" && !Ignored(a.Exe)).ToList();
        if (also != 0) windows.Insert(0, also);
        windows = [.. windows.Take(layout.Zones.Count)]; Note(windows); int done = 0;
        for (int i = 0; i < windows.Count; i++) if (await MoveAsync(windows[i], Pixels(screen, layout.Zones[i]))) { done++; Remember(windows[i]); }
        return (done, windows.Count - done);
    }

    public static async Task SendAsync(nint h, Display screen)
    {
        var place = PlaceOf(h, null); Note([h]); await MoveAsync(h, place.Area.In(Area(screen)), place.Maximized); Remember(h);
    }

    // ---------- Recordar cada aplicación ----------

    static WindowPlace PlaceOf(nint h, WindowPlace? known)
    {
        var d = ScreenOf(h); bool max = WindowTracker.IsZoomed(h); // de una maximizada no se sabe su tamaño normal: vale el último, o uno holgado
        return new() { Screen = d.Key, Maximized = max, Area = max ? known?.Area ?? new(0.15, 0.1, 0.7, 0.8) : Zone.Of(Bounds(h), Area(d)) };
    }

    public static void Remember(nint h)
    {
        if (!S.Remember || !WindowTracker.IsAppWindow(h) || Native.IsIconic(h) || !Resizable(h) || WindowTracker.Identify(h) is not { } a || Ignored(a.Exe) || WindowTracker.IsFullscreen(h, ScreenOf(h).Bounds)) return;
        var old = S.Places.GetValueOrDefault(a.Launch); var now = PlaceOf(h, old);
        if (old is not null && old.Screen == now.Screen && old.Maximized == now.Maximized && old.Area == now.Area) return;
        S.Places[a.Launch] = now; App.SaveSettings();
    }

    static async Task OnOpened(nint h)
    {
        if (!S.Remember && waiting.Count == 0) return;
        // Windows avisa al crearla; tarda un poco en tener título y verse.
        int tries = 0; while (!WindowTracker.IsAppWindow(h)) { if (++tries > 20) return; await Task.Delay(150); }
        if (!Resizable(h) || WindowTracker.Identify(h) is not { } a) return;
        waiting.RemoveAll(w => w.Until < DateTime.Now);
        var place = waiting.FirstOrDefault(w => w.Launch.Equals(a.Launch, StringComparison.OrdinalIgnoreCase)) is { } mine && waiting.Remove(mine) ? mine.Place
            : S.Remember && !Ignored(a.Exe) && S.Places.TryGetValue(a.Launch, out var known) && !WindowTracker.InOrder().Any(o => o != h && WindowTracker.Identify(o)?.Launch == a.Launch) ? known : null; // la segunda ventana de un programa sale donde él quiera
        if (place is null) return;
        await RestoreAsync(h, place); await Task.Delay(500); // muchos programas se recolocan solos justo después de aparecer
        var d = Displays.Find(place.Screen) ?? Displays.Primary; if (!place.Maximized && Bounds(h) != place.Area.In(Area(d))) await RestoreAsync(h, place);
    }
    static Task<bool> RestoreAsync(nint h, WindowPlace p, bool raise = false) => MoveAsync(h, p.Area.In(Area(Displays.Find(p.Screen) ?? Displays.Primary)), p.Maximized, raise);

    // ---------- Perfiles ----------

    public static List<ProfileWindow> Capture() => [.. Visible().Select(h => (Window: h, App: WindowTracker.Identify(h))).Where(w => w.App is { } a && a.Launch != "nova:windows")
        .Select(w => new ProfileWindow { Launch = w.App!.Value.Launch, Name = Modules.Find(w.App.Value.Launch)?.Name ?? WindowTracker.NameOf(w.App.Value.Launch), Place = PlaceOf(w.Window, null) })];

    /// <returns>Cuántas ventanas había que abrir.</returns>
    public static async Task<int> Apply(WindowProfile profile)
    {
        var open = WindowTracker.InOrder().Select(h => (Window: h, WindowTracker.Identify(h)?.Launch)).Where(w => w.Launch is not null).ToList();
        var found = new List<(nint Window, WindowPlace Place)>(); var missing = new List<ProfileWindow>();
        foreach (var w in profile.Windows)
        {
            int at = open.FindIndex(o => o.Launch!.Equals(w.Launch, StringComparison.OrdinalIgnoreCase));
            if (at < 0) missing.Add(w); else { found.Add((open[at].Window, w.Place)); open.RemoveAt(at); }
        }
        Note(found.Select(f => f.Window));
        foreach (var (h, place) in Enumerable.Reverse(found)) await RestoreAsync(h, place, raise: true); // de abajo arriba, para que queden en el mismo orden
        if (!profile.OpenMissing) return missing.Count;
        foreach (var w in missing) { waiting.Add(new(w.Launch, w.Place, DateTime.Now.AddSeconds(45))); if (Modules.Find(w.Launch) is { } m) m.Open(); else Launch.Open(w.Launch); }
        return missing.Count;
    }
}
