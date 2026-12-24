using System.Drawing;

namespace Nova.Core;

/// <summary>Parte de un monitor, en fracciones de su área de trabajo: vale para cualquier resolución.</summary>
public readonly record struct Zone(double X, double Y, double W, double H)
{
    internal double Right => X + W;
    internal double Bottom => Y + H;

    /// <summary>Los bordes compartidos caen en el mismo píxel, y la separación entre ventanas es igual que la del borde del monitor.</summary>
    public Rectangle In(Rectangle area, int gap = 0)
    {
        int left = area.Left + gap + Round((area.Width - gap) * X), top = area.Top + gap + Round((area.Height - gap) * Y);
        int right = area.Left + Round((area.Width - gap) * Right), bottom = area.Top + Round((area.Height - gap) * Bottom);
        return Rectangle.FromLTRB(left, top, Math.Max(left + 1, right), Math.Max(top + 1, bottom));
        static int Round(double v) => (int)Math.Round(v);
    }

    public static Zone Of(Rectangle window, Rectangle area) => new((window.Left - area.Left) / (double)area.Width, (window.Top - area.Top) / (double)area.Height, window.Width / (double)area.Width, window.Height / (double)area.Height);
}

public sealed class WindowLayout
{
    public string Name { get; set; } = "";
    public List<Zone> Zones { get; set; } = [];

    static WindowLayout L(string name, params Zone[] zones) => new() { Name = name, Zones = [.. zones] };
    const double T = 1.0 / 3;
    public static readonly WindowLayout[] Presets =
    [
        L("Mitades", new(0, 0, 0.5, 1), new(0.5, 0, 0.5, 1)), L("Tercios", new(0, 0, T, 1), new(T, 0, T, 1), new(2 * T, 0, T, 1)), L("Cuadrantes", new(0, 0, 0.5, 0.5), new(0.5, 0, 0.5, 0.5), new(0, 0.5, 0.5, 0.5), new(0.5, 0.5, 0.5, 0.5)),
        L("Dos tercios y uno", new(0, 0, 2 * T, 1), new(2 * T, 0, T, 1)), L("Un tercio y dos", new(0, 0, T, 1), new(T, 0, 2 * T, 1)), L("Principal y dos", new(0, 0, 0.6, 1), new(0.6, 0, 0.4, 0.5), new(0.6, 0.5, 0.4, 0.5)),
        L("Centro ancho", new(0.25, 0, 0.5, 1), new(0, 0, 0.25, 1), new(0.75, 0, 0.25, 1)), L("Arriba y abajo", new(0, 0, 1, 0.5), new(0, 0.5, 1, 0.5)),
    ];

    // ---------- Editar ----------

    /// <summary>Ninguna zona puede quedar más estrecha que esto.</summary>
    public const double Least = 0.1;
    static bool Same(double a, double b) => Math.Abs(a - b) < 0.0005;

    /// <param name="vertical">true: queda una a la izquierda y otra a la derecha.</param>
    /// <param name="at">Dónde se corta, en fracciones de la zona.</param>
    public bool Split(int index, bool vertical, double at = 0.5)
    {
        var z = Zones[index]; double size = vertical ? z.W : z.H; if (size * at < Least - 0.0005 || size * (1 - at) < Least - 0.0005) return false;
        Zones[index] = vertical ? z with { W = z.W * at } : z with { H = z.H * at };
        Zones.Insert(index + 1, vertical ? new(z.X + z.W * at, z.Y, z.W * (1 - at), z.H) : new(z.X, z.Y + z.H * at, z.W, z.H * (1 - at)));
        return true;
    }

    /// <summary>Quita una zona y reparte su sitio entre las que ocupan entero uno de sus lados.</summary>
    /// <returns>false si no hay ningún lado así: quedaría un hueco.</returns>
    public bool Remove(int index)
    {
        var z = Zones[index];
        bool Within(double from, double to, double min, double max) => from >= min - 0.0005 && to <= max + 0.0005;
        (Func<Zone, bool> Touches, Func<Zone, Zone> Grow, bool Column)[] sides =
        [
            (o => Same(o.Right, z.X) && Within(o.Y, o.Bottom, z.Y, z.Bottom), o => o with { W = o.W + z.W }, true), (o => Same(o.X, z.Right) && Within(o.Y, o.Bottom, z.Y, z.Bottom), o => o with { X = z.X, W = o.W + z.W }, true),
            (o => Same(o.Bottom, z.Y) && Within(o.X, o.Right, z.X, z.Right), o => o with { H = o.H + z.H }, false), (o => Same(o.Y, z.Bottom) && Within(o.X, o.Right, z.X, z.Right), o => o with { Y = z.Y, H = o.H + z.H }, false),
        ];
        foreach (var (touches, grow, column) in sides)
        {
            if (!Same(Zones.Where(touches).Sum(o => column ? o.H : o.W), column ? z.H : z.W)) continue;
            for (int i = 0; i < Zones.Count; i++) if (i != index && touches(Zones[i])) Zones[i] = grow(Zones[i]);
            Zones.RemoveAt(index); return true;
        }
        return false;
    }

    /// <summary>Mueve la línea que separa zonas; se para antes de dejar alguna demasiado estrecha.</summary>
    /// <returns>Dónde ha quedado.</returns>
    public double MoveLine(bool vertical, double from, double to)
    {
        var before = Zones.Where(z => Same(vertical ? z.Right : z.Bottom, from)).ToList(); var after = Zones.Where(z => Same(vertical ? z.X : z.Y, from)).ToList();
        if (before.Count == 0 || after.Count == 0) return from;
        double min = before.Max(z => vertical ? z.X : z.Y) + Least, max = after.Min(z => vertical ? z.Right : z.Bottom) - Least; if (min > max) return from;
        to = Math.Clamp(to, min, max);
        for (int i = 0; i < Zones.Count; i++)
        {
            var z = Zones[i];
            if (Same(vertical ? z.Right : z.Bottom, from)) Zones[i] = vertical ? z with { W = to - z.X } : z with { H = to - z.Y };
            else if (Same(vertical ? z.X : z.Y, from)) Zones[i] = vertical ? z with { X = to, W = z.Right - to } : z with { Y = to, H = z.Bottom - to };
        }
        return to;
    }

    /// <summary>Las líneas que se pueden arrastrar.</summary>
    public IEnumerable<(bool Vertical, double At, double From, double To)> Lines()
    {
        foreach (bool v in new[] { true, false })
            foreach (var g in Zones.Where(z => (v ? z.X : z.Y) > 0.0005).GroupBy(z => Math.Round(v ? z.X : z.Y, 3)))
                yield return (v, v ? g.First().X : g.First().Y, g.Min(z => v ? z.Y : z.X), g.Max(z => v ? z.Bottom : z.Right));
    }
}

/// <summary>Dónde estaba una ventana, para volver a ponerla ahí aunque cambie la resolución.</summary>
public sealed class WindowPlace
{
    /// <summary>Identificador del monitor; vacío: el principal.</summary>
    public string Screen { get; set; } = "";
    public Zone Area { get; set; }
    public bool Maximized { get; set; }
}

public sealed class ProfileWindow
{
    /// <summary>Con qué se abre: ruta del programa o su identificador.</summary>
    public string Launch { get; set; } = "";
    public string Name { get; set; } = "";
    public WindowPlace Place { get; set; } = new();
}

/// <summary>Qué ventanas van abiertas y dónde: Trabajo, Gaming, Personal…</summary>
public sealed class WindowProfile
{
    public string Name { get; set; } = "";
    public bool OpenMissing { get; set; } = true;
    public List<ProfileWindow> Windows { get; set; } = [];
}

public sealed class WindowSettings
{
    public string Hotkey { get; set; } = "Win+Shift+Z";
    /// <summary>Enseñar las zonas al arrastrar una ventana con Mayús.</summary>
    public bool DragZones { get; set; } = true;
    /// <summary>Volver a abrir cada aplicación donde se dejó. Apagado de serie: muchas ya lo hacen solas.</summary>
    public bool Remember { get; set; }
    public int Gap { get; set; } = 8;
    public List<WindowLayout> Layouts { get; set; } = [];
    /// <summary>Diseño elegido en cada monitor.</summary>
    public Dictionary<string, string> Active { get; set; } = [];
    public Dictionary<string, WindowPlace> Places { get; set; } = [];
    /// <summary>Aplicaciones que no se colocan solas.</summary>
    public List<string> Ignored { get; set; } = [];
    public List<WindowProfile> Profiles { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore] public IEnumerable<WindowLayout> All => WindowLayout.Presets.Concat(Layouts);
    public WindowLayout For(string screen) => All.FirstOrDefault(l => l.Name == Active.GetValueOrDefault(screen)) ?? WindowLayout.Presets[0];
}
