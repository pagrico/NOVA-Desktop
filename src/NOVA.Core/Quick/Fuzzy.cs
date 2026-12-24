using System.Globalization;
using System.Text;

namespace Nova.Core.Quick;

public static class Fuzzy
{
    /// <summary>Quita acentos y mayúsculas. Se calcula una vez por elemento, no en cada pulsación.</summary>
    public static string Fold(string text)
    {
        if (Ascii.IsValid(text)) return text.ToLowerInvariant(); // lo habitual: sin acentos que separar
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    public static bool HasWords(string name, string query) => Fold(name) is var folded && Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(folded.Contains);

    /// <summary>0 = no coincide. Igual &gt; empieza por &gt; palabra empieza por &gt; iniciales &gt; contiene &gt; letras en orden.</summary>
    public static int Score(string folded, string query)
    {
        if (query.Length == 0) return 1;
        if (folded == query) return 1000;
        int shortness = Math.Max(0, 60 - folded.Length);
        int at = folded.IndexOf(query, StringComparison.Ordinal);
        if (at == 0) return 800 + shortness;
        while (at > 0)
        {
            if (!char.IsLetterOrDigit(folded[at - 1])) return 600 + shortness;
            int next = folded.IndexOf(query, at + 1, StringComparison.Ordinal);
            if (next < 0) return 300 + shortness;
            at = next;
        }
        int q = 0; bool start = true;
        foreach (var c in folded) { if (start && c == query[q] && ++q == query.Length) return 450 + shortness; start = !char.IsLetterOrDigit(c); }
        if (query.Length < 3) return 0;
        q = 0; int first = -1;
        for (int i = 0; i < folded.Length; i++)
            if (folded[i] == query[q])
            {
                if (first < 0) first = i;
                if (++q < query.Length) continue;
                int gaps = i - first + 1 - query.Length;
                return gaps > query.Length ? 0 : 150 - 5 * gaps; // letras demasiado sueltas: es casualidad
            }
        return 0;
    }
}
