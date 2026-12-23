using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nova.Core;

public sealed record ModeScreen(string Name, bool Primary, double X, double Y, double Width, double Height);
public sealed record ScreenMode(string Id, string Name, string Color, string Hotkey, IReadOnlyList<ModeScreen> Screens);

/// <summary>Modos de pantalla de Lanzadera, leídos de su «modos.json». NOVA nunca escribe en él.</summary>
public static partial class ScreenModes
{
    /// <summary>El identificador acaba en una línea de órdenes: solo se admite lo que Lanzadera genera.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}\z")] private static partial Regex SafeId { get; }

    /// <returns>null si el texto no es válido, por ejemplo porque se está escribiendo en ese momento.</returns>
    public static (IReadOnlyList<ScreenMode> Modes, string Active)? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json); var root = doc.RootElement; if (root.ValueKind != JsonValueKind.Object) return null;
            var modes = new List<ScreenMode>();
            foreach (var m in Items(root, "modes"))
            {
                if (Text(m, "id") is var id && !SafeId.IsMatch(id)) continue;
                var screens = new List<ModeScreen>();
                foreach (var d in Items(m, "displays"))
                {
                    if (!Flag(d, "enabled")) continue;
                    double w = Number(d, "width"), h = Number(d, "height"); if (w <= 0 || h <= 0) (w, h) = (1920, 1080);
                    bool auto = Flag(d, "autoPosition") && screens.Count > 0; // sin sitio guardado: a la derecha de las demás
                    screens.Add(new(Text(d, "name"), Flag(d, "primary"), auto ? screens.Max(s => s.X + s.Width) : Number(d, "x"), auto ? 0 : Number(d, "y"), w, h));
                }
                modes.Add(new(id, Text(m, "name") is { Length: > 0 } n ? n : "Sin nombre", Text(m, "color"), Text(m, "hotkey"), screens));
            }
            return (modes, Text(root, "lastMode"));
        }
        catch (JsonException) { return null; }
    }

    static IEnumerable<JsonElement> Items(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object) : [];
    static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
    static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    static double Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : 0;
}

/// <summary>Reparto de las tarjetas de modos en el sitio que haya.</summary>
/// <param name="Wide">true: dibujo a la izquierda y nombre a la derecha; false: nombre debajo.</param>
/// <param name="ArtWidth">Hueco para el dibujo de las pantallas.</param>
public readonly record struct ModeTiles(int Columns, double Width, double Height, bool Wide, bool Names, double Pad, double Font, double ArtWidth, double ArtHeight)
{
    public const double Gap = 8;

    /// <summary>Prueba con cada número de columnas y se queda con el que deja los dibujos más grandes sin dejar huecos.</summary>
    public static ModeTiles Fit(double width, double height, int count, bool names)
    {
        ModeTiles best = default; double top = -1;
        for (int columns = 1; columns <= Math.Max(1, count); columns++)
        {
            int rows = (Math.Max(1, count) + columns - 1) / columns; var t = Cell(Math.Max(1, Math.Floor((width - Gap * (columns - 1)) / columns)), Math.Max(1, Math.Floor((height - Gap * (rows - 1)) / rows)), columns, names);
            double score = Math.Min(t.ArtWidth / 2, t.ArtHeight) * count / (columns * rows) * (names && !t.Names ? 0.6 : 1); if (score > top) (best, top) = (t, score); // los dibujos suelen ser el doble de anchos que altos
        }
        return best;
    }

    static ModeTiles Cell(double w, double h, int columns, bool names)
    {
        double pad = Math.Clamp(Math.Min(w, h) * 0.12, 4, 16), font = Math.Clamp(h * 0.13, 11.5, 18); bool wide = w > h * 1.9; names &= wide ? w >= 120 : h >= 62 && w >= 70;
        double artW = w - pad * 2, artH = h - pad * 2; if (names && wide) artW = artW * (w < 170 ? 0.34 : 0.42) - pad; else if (names) artH -= font * 1.4 + pad * 0.7;
        return new(columns, w, h, wide, names, pad, font, Math.Max(1, artW), Math.Max(1, artH));
    }
}
