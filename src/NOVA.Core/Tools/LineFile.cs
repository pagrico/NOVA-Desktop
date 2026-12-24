using System.Text;

namespace Nova.Core.Tools;

/// <summary>Lee un texto enorme por líneas sin cargarlo: solo apunta dónde empieza una de cada 128.</summary>
public sealed class LineFile : IDisposable
{
    const int Step = 128, Block = 8 << 20; public const int MaxLine = 4000;
    readonly FileStream file; readonly Encoding encoding; readonly int wide; readonly long skip;
    readonly List<long> starts = []; long end; long scanned; bool open;
    readonly Dictionary<int, string[]> cache = []; readonly Lock gate = new();
    /// <summary>Líneas encontradas hasta ahora.</summary>
    public int Count { get; private set; }
    public long Length => file.Length;
    public double Progress => file.Length == 0 ? 1 : (double)scanned / file.Length;

    public LineFile(string path)
    {
        file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); var head = new byte[4096]; int n = file.Read(head);
        (encoding, wide, skip) = head switch { [0xFF, 0xFE, ..] when n > 1 => (Encoding.Unicode, 2, 2L), [0xFE, 0xFF, ..] when n > 1 => (Encoding.BigEndianUnicode, 2, 2L), [0xEF, 0xBB, 0xBF, ..] when n > 2 => (Encoding.UTF8, 1, 3L), _ => (IsUtf8(head.AsSpan(0, n)) ? Encoding.UTF8 : Encoding.Latin1, 1, 0L) };
        end = scanned = skip;
    }
    static bool IsUtf8(ReadOnlySpan<byte> s) { for (int cut = 0; cut < 4 && cut <= s.Length; cut++) if (System.Text.Unicode.Utf8.IsValid(s[..^cut])) return true; return false; } // el trozo puede acabar a mitad de letra

    /// <summary>Recorre lo que falte. Se puede volver a llamar si el archivo crece. Si ha encogido, empieza de cero.</summary>
    public void Scan(CancellationToken ct, Action? step = null)
    {
        if (file.Length < scanned) lock (gate) { starts.Clear(); cache.Clear(); Count = 0; end = scanned = skip; open = false; }
        var buffer = new byte[1 << 20];
        while (true)
        {
            ct.ThrowIfCancellationRequested(); int n = RandomAccess.Read(file.SafeFileHandle, buffer, scanned); if (wide == 2) n &= ~1; if (n == 0) break;
            lock (gate)
            {
                if (!open) { Begin(scanned); open = true; }
                for (int i = 0; i < n;)
                {
                    int at = buffer.AsSpan(i, n - i).IndexOf((byte)'\n'); if (at < 0) break; at += i;
                    if (wide == 2) { int low = at & ~1; bool real = encoding == Encoding.Unicode ? at == low && buffer[low + 1] == 0 : at != low && buffer[low] == 0; if (!real) { i = at + 1; continue; } at = low; }
                    end = scanned + at + wide; i = at + wide; if (end < file.Length || i < n) Begin(end); else open = false; // un salto al final no abre otra línea
                }
                scanned += n; cache.Remove((Count - 1) / Step);
            }
            step?.Invoke();
        }
        void Begin(long offset) { if (Count % Step == 0) starts.Add(offset); Count++; }
    }

    public string this[int line] { get { lock (gate) { if (line < 0 || line >= Count) return ""; int b = line / Step; if (!cache.TryGetValue(b, out var lines)) { if (cache.Count > 60) cache.Clear(); cache[b] = lines = Load(b); } return lines[line % Step]; } } }

    string[] Load(int b)
    {
        long from = starts[b], to = b + 1 < starts.Count ? starts[b + 1] : scanned; int size = (int)Math.Min(to - from, Block); var bytes = new byte[size]; size = RandomAccess.Read(file.SafeFileHandle, bytes, from);
        var lines = encoding.GetString(bytes, 0, size).Split('\n'); var result = new string[Step];
        for (int i = 0; i < Step; i++) { var l = i < lines.Length ? lines[i].TrimEnd('\r') : ""; result[i] = l.Length > MaxLine ? l[..MaxLine] + "…" : l; }
        return result;
    }

    /// <summary>Números de las líneas que cumplen algo.</summary>
    public List<int> Find(Func<string, bool> wanted, int max, CancellationToken ct)
    {
        var found = new List<int>(); for (int b = 0, blocks = (Count + Step - 1) / Step; b < blocks && found.Count < max; b++)
        {
            ct.ThrowIfCancellationRequested(); string[] lines; lock (gate) { if (b >= starts.Count) break; lines = Load(b); }
            for (int i = 0; i < Step && b * Step + i < Count && found.Count < max; i++) if (wanted(lines[i])) found.Add(b * Step + i);
        }
        return found;
    }
    public void Dispose() => file.Dispose();
}
