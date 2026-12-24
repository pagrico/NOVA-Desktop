using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Nova.Core.Media;

/// <summary>Cuándo se hizo una foto JPEG, leyendo solo su cabecera. Preguntárselo a Windows cuesta unas cien veces más por foto.</summary>
public static class ExifDate
{
    public static DateTime? Read(string path) { using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); return Read(f); }

    public static DateTime? Read(Stream s)
    {
        var head = new byte[4]; if (!Fill(s, head.AsSpan(0, 2)) || head[0] != 0xFF || head[1] != 0xD8) return null;
        for (int i = 0; i < 30 && Fill(s, head) && head[0] == 0xFF && head[1] is not (0xDA or 0xD9); i++)
        {
            int size = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(2)) - 2; if (size < 0) return null; if (head[1] != 0xE1) { s.Seek(size, SeekOrigin.Current); continue; }
            var data = new byte[size]; if (!Fill(s, data)) return null; if (data.AsSpan().StartsWith("Exif\0\0"u8)) return Tiff(data.AsSpan(6));
        }
        return null;
    }
    static bool Fill(Stream s, Span<byte> to) => s.ReadAtLeast(to, to.Length, false) == to.Length;

    static DateTime? Tiff(ReadOnlySpan<byte> t)
    {
        if (t.Length < 8) return null; bool little = t[0] == 'I'; var main = Find(t, U32(t, 4, little), little, 0x8769, 0x0132);
        var text = main.First is { } sub && Find(t, U32(t, sub + 8, little), little, 0x9003, 0x9004) is var x && (x.First ?? x.Second) is { } at ? at : main.Second; if (text is null) return null;
        long from = U32(t, text.Value + 8, little); if (from + 19 > t.Length) return null;
        return DateTime.TryParseExact(Encoding.ASCII.GetString(t.Slice((int)from, 19)), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year > 1800 ? d : null;
    }
    /// <summary>Dónde están esas dos etiquetas dentro de un directorio TIFF.</summary>
    static (int? First, int? Second) Find(ReadOnlySpan<byte> t, long at, bool little, int first, int second)
    {
        (int? a, int? b) = (null, null); if (at < 8 || at + 2 > t.Length) return (a, b); int n = U16(t, (int)at, little);
        for (int i = 0; i < n; i++) { long e = at + 2 + i * 12; if (e + 12 > t.Length) break; int tag = U16(t, (int)e, little); if (tag == first) a = (int)e; else if (tag == second) b = (int)e; }
        return (a, b);
    }
    static int U16(ReadOnlySpan<byte> t, int at, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(t[at..]) : BinaryPrimitives.ReadUInt16BigEndian(t[at..]);
    static long U32(ReadOnlySpan<byte> t, int at, bool little) => little ? BinaryPrimitives.ReadUInt32LittleEndian(t[at..]) : BinaryPrimitives.ReadUInt32BigEndian(t[at..]);
}
