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
    static bool HasAll(string folded, string query) { foreach (var word in query.AsSpan().Split(' ')) if (!folded.AsSpan().Contains(query.AsSpan()[word], StringComparison.Ordinal)) return false; return true; }

    /// <summary>0 = no coincide. Igual &gt; empieza por &gt; palabra empieza por &gt; iniciales &gt; contiene &gt; palabras sueltas &gt; letras en orden.</summary>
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
        if (query.Contains(' ')) return HasAll(folded, query) ? 290 : 0; // palabras en otro orden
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

    /// <summary>Lo mismo con una errata (dos desde ocho letras): sobra, falta, cambia o se cruza alguna. Es más lento que <see cref="Score"/>: solo para lo que este no encuentra.</summary>
    public static int Typo(string folded, string query)
    {
        int n = query.Length; if (n is < 4 or > 32) return 0;
        int allowed = n < 8 ? 1 : 2, best = allowed + 1;
        for (int i = 0; i < folded.Length; i++)
        {
            if (i > 0 && char.IsLetterOrDigit(folded[i - 1])) continue;
            if (folded[i] != query[0] && folded[i] != query[1]) continue; // la primera letra casi nunca se falla; como mucho se cruza o se omite
            best = Math.Min(best, Distance(folded.AsSpan(i, Math.Min(folded.Length - i, n + allowed)), query, best));
        }
        return best > allowed ? 0 : 260 - 50 * best + Math.Max(0, 60 - folded.Length) / 2;
    }

    /// <summary>Cambios que hacen falta para que el texto empiece por lo buscado.</summary>
    static int Distance(ReadOnlySpan<char> text, string query, int limit)
    {
        int n = query.Length; Span<int> before = stackalloc int[n + 1], last = stackalloc int[n + 1], row = stackalloc int[n + 1];
        for (int j = 0; j <= n; j++) last[j] = j;
        int best = last[n];
        for (int i = 1; i <= text.Length; i++)
        {
            row[0] = i; int least = i;
            for (int j = 1; j <= n; j++)
            {
                int v = Math.Min(Math.Min(last[j], row[j - 1]) + 1, last[j - 1] + (text[i - 1] == query[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && text[i - 1] == query[j - 2] && text[i - 2] == query[j - 1]) v = Math.Min(v, before[j - 2] + 1);
                row[j] = v; least = Math.Min(least, v);
            }
            best = Math.Min(best, row[n]); if (least > limit) break;
            var t = before; before = last; last = row; row = t;
        }
        return best;
    }
}
