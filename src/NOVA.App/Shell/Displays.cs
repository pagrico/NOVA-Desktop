using System.Drawing;
using System.Runtime.InteropServices;

namespace Nova.App.Shell;

/// <summary>Un monitor conectado.</summary>
/// <param name="Device">Nombre de Windows en este momento («\\.\DISPLAY1»). Cambia al conectar y desconectar pantallas: no se guarda nunca.</param>
sealed record Display(string Device, Rectangle Bounds, Rectangle WorkingArea, bool Primary, double Dpi)
{
    /// <summary>Lo que se guarda en los ajustes: vacío para el principal, sea cual sea en cada momento; para los demás, su identificador, que es siempre el mismo.</summary>
    public string Key => Primary ? "" : Displays.IdOf(Device);
}

/// <summary>Los monitores según Windows ahora mismo. Se pregunta cada vez: la lista de WinForms se queda anticuada un rato al cambiar de pantallas y no tiene un orden fijo.</summary>
static class Displays
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX { public int size; public RECT bounds, work; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE { public int size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string text; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string id, key; }
    delegate bool MonitorProc(nint monitor, nint dc, nint rect, nint l);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc cb, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(nint monitor, ref MONITORINFOEX info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint n, ref DISPLAY_DEVICE d, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    static IReadOnlyList<Display> last = [new("", new(0, 0, 1920, 1080), new(0, 0, 1920, 1080), true, 1)];

    /// <summary>El principal el primero y los demás de izquierda a derecha. Nunca vacía: en mitad de un cambio Windows puede quedarse sin ninguno.</summary>
    public static IReadOnlyList<Display> All
    {
        get
        {
            var found = new List<Display>(); static Rectangle Of(RECT r) => Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            EnumDisplayMonitors(0, 0, (m, _, _, _) =>
            {
                var i = new MONITORINFOEX { size = Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfo(m, ref i)) found.Add(new(i.device, Of(i.bounds), Of(i.work), (i.flags & 1) != 0, GetDpiForMonitor(m, 0, out var x, out _) == 0 ? x / 96.0 : 1));
                return true;
            }, 0);
#if DEBUG
            // Pantallas de mentira para probar resoluciones sin cambiar las de verdad: una por línea, «nombre x y ancho alto principal».
            if (Environment.GetEnvironmentVariable("NOVA_DISPLAYS") is { } file) found = [.. System.IO.File.ReadAllLines(file).Select(l => l.Split(' ')).Select(p => new Display(p[0], new(int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4])), new(int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4])), p[5] == "1", 1))];
#endif
            return found.Any(d => d.Primary) ? last = [.. found.OrderByDescending(d => d.Primary).ThenBy(d => d.Bounds.Left).ThenBy(d => d.Bounds.Top)] : last;
        }
    }

    public static Display Primary => All[0];
    /// <returns>null si ese monitor no está conectado.</returns>
    public static Display? Find(string key) => All.FirstOrDefault(d => d.Key == key);
    public static Display At(Point p) => All.MinBy(d => { long x = Math.Max(0, Math.Max(d.Bounds.Left - p.X, p.X - d.Bounds.Right + 1)), y = Math.Max(0, Math.Max(d.Bounds.Top - p.Y, p.Y - d.Bounds.Bottom + 1)); return x * x + y * y; })!;

    internal static string IdOf(string device)
    {
        var d = new DISPLAY_DEVICE { size = Marshal.SizeOf<DISPLAY_DEVICE>() };
        // Una salida recuerda también monitores que ahora están apagados, y pueden ir antes: solo vale el activo.
        for (uint n = 0; EnumDisplayDevices(device, n, ref d, 1); n++) if ((d.flags & 1) != 0 && d.id.Length > 0) return d.id;
        return device;
    }
}
