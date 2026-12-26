using System.Collections.Concurrent;
using System.Security.Cryptography;
using Nova.Core.Files;

namespace Nova.Core.Tools;

public sealed record DuplicateGroup(long Size, IReadOnlyList<string> Paths)
{
    public long Wasted => Size * (Paths.Count - 1);
}

public static class Duplicates
{
    /// <summary>Tamaño → primeros 64 KB → SHA-256 completo. Solo se leen enteros los que ya coinciden en todo lo demás.</summary>
    public static Task<List<DuplicateGroup>> FindAsync(string root, long minSize, IProgress<string>? progress, CancellationToken ct) => Task.Run(() =>
    {
        progress?.Report("Recorriendo carpetas…");
        var bySize = DirectoryLister.List(root, recursive: true)
            .Where(e => { ct.ThrowIfCancellationRequested(); return !e.IsDirectory && e.Size >= Math.Max(1, minSize) && (e.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0; })
            .GroupBy(e => e.Size).Where(g => g.Count() > 1).ToList();
        var result = new ConcurrentBag<DuplicateGroup>();
        int n = 0;
        Parallel.ForEach(bySize, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 }, group =>
        {
            progress?.Report($"Comparando {Interlocked.Increment(ref n)} de {bySize.Count} tamaños…");
            foreach (var head in group.GroupBy(e => Hash(e.Path, 64 * 1024, ct)).Where(g => g.Key is not null && g.Count() > 1))
                foreach (var full in head.GroupBy(e => group.Key <= 64 * 1024 ? head.Key : Hash(e.Path, long.MaxValue, ct)).Where(g => g.Key is not null && g.Count() > 1))
                    result.Add(new(group.Key, [.. full.Select(e => e.Path).Order()]));
        });
        return result.OrderByDescending(g => g.Wasted).ToList();
    }, ct);

    public static string? Hash(string path, long limit, CancellationToken ct = default)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[(int)Math.Min(limit, 1 << 20)];
            int n;
            while (limit > 0 && (n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, limit))) > 0) { ct.ThrowIfCancellationRequested(); sha.AppendData(buffer, 0, n); limit -= n; }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; } // bloqueado o sin permiso: no se declara duplicado
    }
}

public sealed class SizeNode(string path, string name, bool isFolder)
{
    public string Path { get; } = path;
    public string Name { get; } = name;
    public bool IsFolder { get; } = isFolder;
    public long Size;
    public int Files;
    public List<SizeNode> Children { get; } = [];
}

public static class SpaceAnalyzer
{
    public static Task<SizeNode> AnalyzeAsync(string root, IProgress<long>? progress, CancellationToken ct) => Task.Run(() =>
    {
        long total = 0;
        var node = Walk(new SizeNode(root, System.IO.Path.GetFileName(root.TrimEnd('\\')) is { Length: > 0 } n ? n : root, true), 0);
        return node;

        SizeNode Walk(SizeNode node, int depth)
        {
            ct.ThrowIfCancellationRequested();
            var folders = new List<SizeNode>();
            try
            {
                foreach (var e in DirectoryLister.List(node.Path))
                {
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0 && e.IsDirectory) continue;
                    var child = new SizeNode(e.Path, e.Name, e.IsDirectory) { Size = Math.Max(0, e.Size), Files = e.IsDirectory ? 0 : 1 };
                    if (e.IsDirectory) folders.Add(child); else { node.Size += child.Size; node.Files++; Interlocked.Add(ref total, child.Size); }
                    node.Children.Add(child);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            // Paralelo solo en los primeros niveles: más profundo cuesta más coordinar que leer.
            if (depth < 3) Parallel.ForEach(folders, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 8 }, f => Walk(f, depth + 1));
            else foreach (var f in folders) Walk(f, depth + 1);
            foreach (var f in folders) { node.Size += f.Size; node.Files += f.Files; }
            node.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
            if (depth > 1 && node.Children.Count > 200) node.Children.RemoveRange(200, node.Children.Count - 200); // el mapa no dibuja más; ahorra memoria
            if (depth < 3) progress?.Report(Interlocked.Read(ref total));
            return node;
        }
    }, ct);

    /// <summary>Lo que ocupa una carpeta con todo lo que lleva dentro. No sigue enlaces, y lo que no se puede leer no cuenta.</summary>
    public static long Total(string root, CancellationToken ct)
    {
        long total = 0; var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (var size in new System.IO.Enumeration.FileSystemEnumerable<long>(root, (ref System.IO.Enumeration.FileSystemEntry e) => e.IsDirectory ? 0 : e.Length, all) { ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0 }) { ct.ThrowIfCancellationRequested(); total += size; }
        return total;
    }

    public static Task<List<string>> EmptyFoldersAsync(string root, CancellationToken ct) => Task.Run(() =>
    {
        var result = new List<string>();
        IsEmpty(root, true);
        return result;

        bool IsEmpty(string dir, bool top)
        {
            ct.ThrowIfCancellationRequested();
            bool empty = true;
            try
            {
                foreach (var e in DirectoryLister.List(dir))
                    if (!e.IsDirectory || (e.Attributes & FileAttributes.ReparsePoint) != 0 || !IsEmpty(e.Path, false)) empty = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            if (empty && !top) result.Add(dir);
            return empty;
        }
    }, ct);
}

public enum CompareState { OnlyLeft, OnlyRight, Different, Same }
public sealed record CompareItem(string Relative, CompareState State, FileEntry? Left, FileEntry? Right);

public static class FolderCompare
{
    public static Task<List<CompareItem>> RunAsync(string left, string right, bool byHash, CancellationToken ct) => Task.Run(() =>
    {
        Dictionary<string, FileEntry> Read(string root) => DirectoryLister.List(root, recursive: true).Where(e => { ct.ThrowIfCancellationRequested(); return !e.IsDirectory; })
            .ToDictionary(e => Path.GetRelativePath(root, e.Path), StringComparer.OrdinalIgnoreCase);
        var l = Read(left); var r = Read(right);
        return l.Keys.Union(r.Keys, StringComparer.OrdinalIgnoreCase).Order(NaturalComparer.Instance).Select(k =>
        {
            l.TryGetValue(k, out var a); r.TryGetValue(k, out var b);
            if (b is null) return new CompareItem(k, CompareState.OnlyLeft, a, null);
            if (a is null) return new CompareItem(k, CompareState.OnlyRight, null, b);
            // FAT guarda las fechas con 2 s de precisión.
            bool same = a.Size == b.Size && (byHash ? Duplicates.Hash(a.Path, long.MaxValue, ct) is { } h && h == Duplicates.Hash(b.Path, long.MaxValue, ct) : Math.Abs((a.Modified - b.Modified).TotalSeconds) <= 2);
            return new CompareItem(k, same ? CompareState.Same : CompareState.Different, a, b);
        }).ToList();
    }, ct);
}
