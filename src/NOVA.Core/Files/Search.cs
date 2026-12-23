using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace Nova.Core.Files;

/// <summary>Consulta combinable: <c>informe ext:pdf,docx size:&gt;10mb date:30d type:documento content:"texto"</c></summary>
public sealed partial class SearchQuery
{
    readonly List<Func<FileEntry, bool>> filters = [];
    string? content;
    public bool IsEmpty => filters.Count == 0 && content is null;

    [GeneratedRegex("""(?:(?<key>\w+):)?(?:"(?<val>[^"]*)"|(?<val>\S+))""")]
    private static partial Regex Token();
    [GeneratedRegex(@"^(?<op>[<>]?)(?<n>\d+(?:[.,]\d+)?)(?<u>b|kb|mb|gb|tb)?$", RegexOptions.IgnoreCase)]
    private static partial Regex SizePattern();
    [GeneratedRegex(@"^(?<n>\d+)(?<u>[dhms])$", RegexOptions.IgnoreCase)]
    private static partial Regex AgePattern();

    /// <exception cref="FormatException">El mensaje explica qué filtro está mal escrito.</exception>
    public static SearchQuery Parse(string text, DateTime? now = null)
    {
        var q = new SearchQuery();
        var today = now ?? DateTime.Now;
        foreach (Match m in Token().Matches(text))
        {
            var val = m.Groups["val"].Value;
            if (val.Length == 0) continue;
            switch (m.Groups["key"].Value.ToLowerInvariant())
            {
                case "": q.AddName(val); break;
                case "ext": q.AddExtension(val); break;
                case "size" or "tamaño": q.AddSize(val); break;
                case "date" or "fecha": q.AddDate(val, today); break;
                case "type" or "tipo": q.AddKind(val); break;
                case "content" or "contenido": q.content = val; q.filters.Add(e => !e.IsDirectory && e.Size is > 0 and < 50 << 20); break;
                default: q.AddName(m.Value); break;
            }
        }
        return q;
    }

    void AddName(string val)
    {
        if (val.AsSpan().IndexOfAny('*', '?') >= 0) filters.Add(e => FileSystemName.MatchesSimpleExpression(val, e.Name, ignoreCase: true));
        else filters.Add(e => Contains(e.Name, val));
    }

    static bool Contains(string name, string val) =>
        name.Contains(val, StringComparison.OrdinalIgnoreCase) ||
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, val, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    void AddExtension(string val)
    {
        var set = val.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => "." + x.TrimStart('.', '*').ToLowerInvariant()).ToHashSet();
        filters.Add(e => !e.IsDirectory && set.Contains(e.Extension));
    }

    void AddSize(string val)
    {
        var m = SizePattern().Match(val);
        if (!m.Success) throw new FormatException($"Tamaño no válido: «{val}». Ejemplo: size:>10mb");
        double mult = m.Groups["u"].Value.ToLowerInvariant() switch { "kb" => 1L << 10, "mb" => 1L << 20, "gb" => 1L << 30, "tb" => 1L << 40, _ => 1 };
        var bytes = double.Parse(m.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * mult;
        bool less = m.Groups["op"].Value == "<";
        filters.Add(e => !e.IsDirectory && (less ? e.Size < bytes : e.Size >= bytes));
    }

    void AddDate(string val, DateTime now)
    {
        if (AgePattern().Match(val) is { Success: true } age)
        {
            var n = int.Parse(age.Groups["n"].Value, CultureInfo.InvariantCulture);
            // m = meses y s = semanas: nadie busca archivos por minutos.
            var from = age.Groups["u"].Value.ToLowerInvariant() switch { "h" => now.AddHours(-n), "s" => now.AddDays(-7 * n), "m" => now.AddMonths(-n), _ => now.AddDays(-n) };
            filters.Add(e => e.Modified >= from);
            return;
        }
        bool before = val.StartsWith('<');
        if (!DateTime.TryParseExact(val.TrimStart('<', '>'), ["yyyy-MM-dd", "yyyy-MM", "yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new FormatException($"Fecha no válida: «{val}». Ejemplos: date:30d, date:>2025-01-31");
        filters.Add(e => before ? e.Modified < date : e.Modified >= date);
    }

    static bool Prefix(string text, string start) => CultureInfo.InvariantCulture.CompareInfo.IsPrefix(text, start, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    void AddKind(string val)
    {
        var kinds = Enum.GetValues<FileKind>().Where(k =>
            k.ToString().StartsWith(val, StringComparison.OrdinalIgnoreCase) ||
            Prefix(FileKinds.Label(k), val) || Prefix(val, FileKinds.Label(k))).ToHashSet();
        if (kinds.Count == 0) throw new FormatException($"Tipo no válido: «{val}». Usa imagen, video, audio, documento, codigo, comprimido, app o carpeta");
        filters.Add(e => kinds.Contains(FileKinds.Of(e.Name, e.IsDirectory)));
    }

    public bool Matches(FileEntry e)
    {
        foreach (var f in filters) if (!f(e)) return false;
        return content is null || FileContains(e.Path, content);
    }

    static bool FileContains(string path, string text)
    {
        try { return File.ReadLines(path).Any(l => l.Contains(text, StringComparison.OrdinalIgnoreCase)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

public static class FileSearch
{
    /// <summary>Recorre las carpetas en paralelo. <paramref name="found"/> se llama desde varios hilos.</summary>
    public static Task RunAsync(IEnumerable<string> roots, SearchQuery query, bool includeHidden, Action<FileEntry> found, CancellationToken ct) => Task.Run(() =>
    {
        using var pending = new BlockingCollection<string>();
        int open = 0;
        foreach (var r in roots) { Interlocked.Increment(ref open); pending.Add(r, ct); }
        if (open == 0) return;
        var workers = Enumerable.Range(0, Math.Clamp(Environment.ProcessorCount, 2, 8)).Select(_ => Task.Run(() =>
        {
            foreach (var dir in pending.GetConsumingEnumerable(ct))
            {
                try
                {
                    foreach (var e in DirectoryLister.List(dir))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (e.IsHidden && !includeHidden) continue;
                        if (query.Matches(e)) found(e);
                        if (e.IsDirectory && (e.Attributes & FileAttributes.ReparsePoint) == 0) { Interlocked.Increment(ref open); pending.Add(e.Path, ct); }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // carpeta inaccesible: se omite y sigue la búsqueda
                finally { if (Interlocked.Decrement(ref open) == 0) pending.CompleteAdding(); }
            }
        }, ct)).ToArray();
        try { Task.WaitAll(workers); }
        catch (AggregateException ex) when (ex.InnerExceptions.All(i => i is OperationCanceledException)) { throw new OperationCanceledException(ct); }
    }, ct);
}
