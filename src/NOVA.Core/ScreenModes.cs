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
