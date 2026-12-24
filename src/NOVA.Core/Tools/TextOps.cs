using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nova.Core.Tools;

/// <summary>Limpiar y transformar textos. Cada operación recibe el texto y devuelve otro.</summary>
public static partial class TextOps
{
    static string Lines(string t, Func<IEnumerable<string>, IEnumerable<string>> change) { bool crlf = t.Contains("\r\n"); return string.Join(crlf ? "\r\n" : "\n", change(t.ReplaceLineEndings("\n").Split('\n'))); }
    static StringComparer Alphabetic => StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);

    public static readonly (string Group, string Name, Func<string, string> Run)[] All =
    [
        ("Limpiar", "Quitar espacios sobrantes", t => Lines(t, l => l.Select(x => Spaces().Replace(x, " ").Trim()))),
        ("Limpiar", "Quitar líneas vacías", t => Lines(t, l => l.Where(x => x.Trim().Length > 0))),
        ("Limpiar", "Quitar líneas repetidas", t => Lines(t, l => l.Distinct())),
        ("Limpiar", "Quitar acentos", NoAccents),
        ("Limpiar", "Quitar etiquetas HTML", t => System.Net.WebUtility.HtmlDecode(Tags().Replace(Breaks().Replace(t, "\n"), ""))),
        ("Mayúsculas", "MAYÚSCULAS", t => t.ToUpper()), ("Mayúsculas", "minúsculas", t => t.ToLower()), ("Mayúsculas", "Cada Palabra", t => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(t.ToLower())),
        ("Mayúsculas", "Como en una frase", t => Sentence().Replace(t.ToLower(), m => m.Value.ToUpper())),
        ("Líneas", "Ordenar de la A a la Z", t => Lines(t, l => l.Order(Alphabetic))), ("Líneas", "Ordenar de la Z a la A", t => Lines(t, l => l.OrderDescending(Alphabetic))), ("Líneas", "Invertir el orden", t => Lines(t, l => l.Reverse())),
        ("Líneas", "Numerar", t => Lines(t, l => l.Select((x, i) => $"{i + 1}. {x}"))), ("Líneas", "Unir en una sola", t => string.Join(" ", t.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))), ("Líneas", "Separar por comas", t => string.Join("\n", t.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))),
        ("Codificar", "A Base64", t => Convert.ToBase64String(Encoding.UTF8.GetBytes(t))), ("Codificar", "De Base64", t => new UTF8Encoding(false, true).GetString(Convert.FromBase64String(t.Trim()))),
        ("Codificar", "Para una dirección web", Uri.EscapeDataString), ("Codificar", "Desde una dirección web", Uri.UnescapeDataString),
        ("Codificar", "Para HTML", System.Net.WebUtility.HtmlEncode), ("Codificar", "Desde HTML", System.Net.WebUtility.HtmlDecode),
    ];

    /// <summary>La ñ se queda: no es una n con acento.</summary>
    static string NoAccents(string t)
    {
        var sb = new StringBuilder(t.Length); var d = t.Normalize(NormalizationForm.FormD);
        for (int i = 0; i < d.Length; i++) if (CharUnicodeInfo.GetUnicodeCategory(d[i]) != UnicodeCategory.NonSpacingMark || d[i] == '\u0303' && i > 0 && d[i - 1] is 'n' or 'N') sb.Append(d[i]);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static (int Characters, int Words, int Lines) Count(string t) => (t.Length, Words().Count(t), t.Length == 0 ? 0 : t.AsSpan().Count('\n') + 1);

    // ---------- JSON ----------

    static readonly JsonDocumentOptions Strict = new() { MaxDepth = 256 };
    /// <returns>El JSON ordenado, o dónde está el fallo (líneas y columnas desde 1).</returns>
    public static (string? Text, string? Error, int Line, int Column) Json(string text, bool indent, bool sort = false)
    {
        try
        {
            using var d = JsonDocument.Parse(text, Strict); using var s = new MemoryStream();
            using (var w = new Utf8JsonWriter(s, new() { Indented = indent, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 256 })) { if (sort) Sorted(d.RootElement, w); else d.RootElement.WriteTo(w); }
            return (Encoding.UTF8.GetString(s.ToArray()), null, 0, 0);
        }
        catch (JsonException ex)
        {
            int line = (int)(ex.LineNumber ?? 0); var row = text.Split('\n').ElementAtOrDefault(line) ?? ""; var bytes = Encoding.UTF8.GetBytes(row); // la posición viene en bytes: con acentos no es la columna
            int column = Encoding.UTF8.GetCharCount(bytes, 0, (int)Math.Min(ex.BytePositionInLine ?? 0, bytes.Length)); return (null, Explain(ex.Message), line + 1, column + 1);
        }
    }
    static void Sorted(JsonElement e, Utf8JsonWriter w)
    {
        if (e.ValueKind == JsonValueKind.Object) { w.WriteStartObject(); foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)) { w.WritePropertyName(p.Name); Sorted(p.Value, w); } w.WriteEndObject(); }
        else if (e.ValueKind == JsonValueKind.Array) { w.WriteStartArray(); foreach (var i in e.EnumerateArray()) Sorted(i, w); w.WriteEndArray(); }
        else e.WriteTo(w);
    }
    static string Explain(string m) => m switch
    {
        _ when m.Contains("trailing comma") => "Sobra una coma antes de cerrar.", _ when m.Contains("does not contain any JSON tokens") => "No hay nada que leer.",
        _ when m.Contains("start of a property name") => "Falta el nombre de una propiedad, entre comillas dobles.", _ when m.Contains("start of a value") => "Falta un valor, o hay algo que no lo es (los textos van entre comillas dobles).",
        _ when m.Contains("after a value") || m.Contains("Expected either ','") => "Falta una coma o cerrar antes de esto.", _ when m.Contains("end of data") || m.Contains("reached end") => "Está incompleto: falta cerrar algo.", _ => "No es JSON válido.",
    };

    [GeneratedRegex(@"[^\S\r\n]+")] private static partial Regex Spaces();
    [GeneratedRegex(@"<(script|style)\b[\s\S]*?</\1>|<[^>]+>", RegexOptions.IgnoreCase)] private static partial Regex Tags();
    [GeneratedRegex(@"<br\s*/?>|</p>|</div>|</li>|</tr>|</h\d>", RegexOptions.IgnoreCase)] private static partial Regex Breaks();
    [GeneratedRegex(@"(?:^|[.!?…]\s+|\n\s*)[¿¡""«(]*\p{L}")] private static partial Regex Sentence();
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’-][\p{L}\p{N}]+)*")] private static partial Regex Words();
}

public static class Passwords
{
    const string Lower = "abcdefghijklmnopqrstuvwxyz", Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ", Digits = "0123456789", Symbols = "!@#$%&*()-_=+[]{};:,.?/", Confusing = "Il1O0o|";

    /// <summary>Al azar de verdad, y con al menos uno de cada tipo elegido.</summary>
    public static string Make(int length, bool upper, bool digits, bool symbols, bool clear)
    {
        var sets = new[] { Lower, upper ? Upper : "", digits ? Digits : "", symbols ? Symbols : "" }.Where(s => s.Length > 0).Select(s => clear ? string.Concat(s.Except(Confusing)) : s).ToArray();
        var all = string.Concat(sets); var made = sets.Take(length).Select(Pick).Concat(Enumerable.Range(0, Math.Max(0, length - sets.Length)).Select(_ => Pick(all))).ToArray();
        System.Security.Cryptography.RandomNumberGenerator.Shuffle(made.AsSpan()); return new(made);
        static char Pick(string s) => s[System.Security.Cryptography.RandomNumberGenerator.GetInt32(s.Length)];
    }
    public static int Bits(int length, bool upper, bool digits, bool symbols, bool clear) => (int)(length * Math.Log2(new[] { Lower, upper ? Upper : "", digits ? Digits : "", symbols ? Symbols : "" }.Sum(s => clear ? s.Except(Confusing).Count() : s.Length)));
}
