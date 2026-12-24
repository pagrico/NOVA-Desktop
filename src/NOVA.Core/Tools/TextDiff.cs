namespace Nova.Core.Tools;

public enum DiffKind { Same, Changed, Removed, Added }

/// <param name="LeftNumber">Número de línea; 0 si a ese lado no hay.</param>
public sealed record DiffRow(DiffKind Kind, int LeftNumber, string Left, int RightNumber, string Right)
{
    /// <summary>La parte que cambia de una línea cambiada: lo que hay entre el principio y el final comunes.</summary>
    public (int Start, int LeftEnd, int RightEnd) Middle()
    {
        int max = Math.Min(Left.Length, Right.Length), a = 0, b = 0;
        while (a < max && Left[a] == Right[a]) a++;
        while (b < max - a && Left[^(b + 1)] == Right[^(b + 1)]) b++;
        return (a, Left.Length - b, Right.Length - b);
    }
}

/// <summary>Compara textos por líneas con el algoritmo de Myers: el menor número de cambios.</summary>
public static class TextDiff
{
    /// <summary>Con más diferencias que estas ya son textos distintos: lo del medio se da por cambiado entero, para no gastar memoria sin fin.</summary>
    const int MaxEdits = 3000;

    public static List<DiffRow> Compare(string left, string right, bool ignoreCase = false, bool ignoreSpaces = false)
    {
        string[] a = Split(left), b = Split(right); string Key(string s) { if (ignoreSpaces) s = string.Concat(s.Where(c => !char.IsWhiteSpace(c))); return ignoreCase ? s.ToUpperInvariant() : s; }
        var ids = new Dictionary<string, int>(); int Id(string s) { var k = Key(s); if (!ids.TryGetValue(k, out var i)) ids[k] = i = ids.Count; return i; } // comparar números es mucho más rápido que comparar textos
        int[] x = [.. a.Select(Id)], y = [.. b.Select(Id)];
        int start = 0, end = 0; while (start < x.Length && start < y.Length && x[start] == y[start]) start++;
        while (end < x.Length - start && end < y.Length - start && x[^(end + 1)] == y[^(end + 1)]) end++;
        var rows = new List<DiffRow>(); for (int i = 0; i < start; i++) rows.Add(new(DiffKind.Same, i + 1, a[i], i + 1, b[i]));
        int from = start, to = start;
        foreach (var (i, j) in Matches(x.AsSpan(start..^end), y.AsSpan(start..^end))) { Gap(start + i, start + j); rows.Add(new(DiffKind.Same, from + 1, a[from], to + 1, b[to])); from++; to++; }
        Gap(x.Length - end, y.Length - end);
        for (int i = 0; i < end; i++) rows.Add(new(DiffKind.Same, from + i + 1, a[from + i], to + i + 1, b[to + i]));
        return rows;

        void Gap(int i, int j)
        {
            for (; from < i && to < j; from++, to++) rows.Add(new(DiffKind.Changed, from + 1, a[from], to + 1, b[to]));
            for (; from < i; from++) rows.Add(new(DiffKind.Removed, from + 1, a[from], 0, ""));
            for (; to < j; to++) rows.Add(new(DiffKind.Added, 0, "", to + 1, b[to]));
        }
    }
    static string[] Split(string t) => t.Length == 0 ? [] : t.ReplaceLineEndings("\n").Split('\n');

    /// <summary>Las líneas que se conservan, en orden.</summary>
    static List<(int, int)> Matches(ReadOnlySpan<int> a, ReadOnlySpan<int> b)
    {
        int n = a.Length, m = b.Length, limit = Math.Min(n + m, MaxEdits); if (n == 0 || m == 0) return [];
        var v = new int[2 * limit + 3]; int zero = limit + 1; var trace = new List<int[]>();
        for (int d = 0; d <= limit; d++)
        {
            for (int k = -d; k <= d; k += 2)
            {
                int i = k == -d || k != d && v[zero + k - 1] < v[zero + k + 1] ? v[zero + k + 1] : v[zero + k - 1] + 1, j = i - k;
                while (i < n && j < m && a[i] == b[j]) { i++; j++; }
                v[zero + k] = i; if (i >= n && j >= m) { trace.Add(v[(zero - d)..(zero + d + 1)]); return Walk(trace, n, m); }
            }
            trace.Add(v[(zero - d)..(zero + d + 1)]);
        }
        return [];
    }

    static List<(int, int)> Walk(List<int[]> trace, int i, int j)
    {
        var found = new List<(int, int)>();
        for (int d = trace.Count - 1; d > 0; d--)
        {
            int At(int k) => k < -(d - 1) || k > d - 1 ? -1 : trace[d - 1][k + d - 1];
            int k = i - j, before = k == -d || k != d && At(k - 1) < At(k + 1) ? k + 1 : k - 1, pi = At(before), pj = pi - before;
            while (i > pi && j > pj) found.Add((--i, --j));
            (i, j) = (pi, pj);
        }
        while (i > 0 && j > 0) found.Add((--i, --j));
        found.Reverse(); return found;
    }
}
