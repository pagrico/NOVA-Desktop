using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using Nova.Core.Files;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace Nova.Core.Archives;

public sealed record ArchiveItem(string Key, bool IsDirectory, long Size, long PackedSize, DateTime Modified, bool Encrypted);
public sealed record OpProgress(string Current, long Done, long Total);
public sealed record ExtractResult(int Files, IReadOnlyList<string> Skipped, IReadOnlyList<string> Damaged);
public sealed class PasswordRequiredException() : Exception("El comprimido está protegido con contraseña o la contraseña no es correcta.");
public sealed class ArchiveBombException(string message) : Exception(message);

public static class ArchiveService
{
    /// <summary>A partir de aquí se vigila la proporción; por debajo, una bomba no hace daño.</summary>
    const long BombFloor = 200L << 20;
    const int BombRatio = 250;

    static bool IsTar(string path) => Path.GetExtension(path).ToLowerInvariant() is ".tar" or ".tgz" or ".tbz2" or ".txz"
        || Path.GetExtension(Path.GetFileNameWithoutExtension(path)).Equals(".tar", StringComparison.OrdinalIgnoreCase) && Path.GetExtension(path).ToLowerInvariant() is ".gz" or ".bz2" or ".xz";

    static bool IsSingleStream(string path) => !IsTar(path) && Path.GetExtension(path).ToLowerInvariant() is ".gz" or ".bz2" or ".xz";

    static string Normalize(string? key)
    {
        var k = (key ?? "").Replace('\\', '/').TrimEnd('/');
        while (k.StartsWith("./")) k = k[2..];
        return k == "." ? "" : k;
    }

    /// <summary>Traduce los errores de la biblioteca a dos casos que la interfaz sabe explicar.</summary>
    static T Guard<T>(string path, Func<T> action)
    {
        try { return action(); }
        catch (Exception ex) when (ex is CryptographicException) { throw new PasswordRequiredException(); }
        catch (Exception ex) when (ex is SharpCompressException or FormatException or InvalidOperationException or IndexOutOfRangeException or ArgumentException or NotSupportedException or EndOfStreamException or InvalidDataException or OverflowException)
        {
            Log.Error($"Comprimido ilegible: {path}", ex);
            throw new InvalidDataException($"No se puede leer «{Path.GetFileName(path)}»: está dañado o usa una variante no compatible.", ex);
        }
    }

    /// <summary>Solo lee los índices; no extrae contenido (los TAR comprimidos obligan a recorrer el flujo).</summary>
    public static List<ArchiveItem> List(string path, string? password = null, CancellationToken ct = default) => Guard(path, () =>
    {
        var items = new List<ArchiveItem>();
        Visit(path, password, listOnly: true, (e, _) => { ct.ThrowIfCancellationRequested(); items.Add(e.Item); return true; });
        return items;
    });

    /// <summary>Contenido directo de una carpeta interior. Crea las carpetas que el comprimido no declara.</summary>
    public static List<FileEntry> Children(string archive, IReadOnlyList<ArchiveItem> items, string inner)
    {
        var prefix = inner.Length == 0 ? "" : inner + "/";
        var folders = new Dictionary<string, (long Size, long Packed, DateTime Date)>(StringComparer.OrdinalIgnoreCase);
        var files = new List<FileEntry>();
        foreach (var it in items)
        {
            if (!it.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || it.Key.Length <= prefix.Length) continue;
            var rest = it.Key[prefix.Length..];
            int slash = rest.IndexOf('/');
            if (slash < 0 && !it.IsDirectory)
                files.Add(new(Path.Combine(archive, (prefix + rest).Replace('/', '\\')), rest, false, it.Size, it.Modified, 0, it.PackedSize));
            else
            {
                var name = slash < 0 ? rest : rest[..slash];
                folders.TryGetValue(name, out var f);
                folders[name] = (f.Size + Math.Max(0, it.Size), f.Packed + Math.Max(0, it.PackedSize), it.Modified > f.Date ? it.Modified : f.Date);
            }
        }
        return [.. folders.Select(f => new FileEntry(Path.Combine(archive, (prefix + f.Key).Replace('/', '\\')), f.Key, true, f.Value.Size, f.Value.Date, FileAttributes.Directory, f.Value.Packed)), .. files];
    }

    readonly record struct Entry(ArchiveItem Item, string? LinkTarget = null, uint Crc = 0);

    static void Visit(string path, string? password, bool listOnly, Func<Entry, Func<Stream>, bool> visit)
    {
        if (IsSingleStream(path))
        {
            visit(new(new(Path.GetFileNameWithoutExtension(path), false, -1, new FileInfo(path).Length, File.GetLastWriteTime(path), false)), () => Decompress(path));
            return;
        }
        if (IsTar(path))
        {
            using var stream = Decompress(path);
            using var reader = new TarReader(stream);
            while (reader.GetNextEntry() is { } t)
            {
                if (t.EntryType is TarEntryType.GlobalExtendedAttributes) continue;
                bool dir = t.EntryType is TarEntryType.Directory;
                var item = new ArchiveItem(Normalize(t.Name), dir, dir ? -1 : t.Length, -1, t.ModificationTime.LocalDateTime, false);
                if (!visit(new(item, string.IsNullOrEmpty(t.LinkName) ? null : t.LinkName), () => t.DataStream ?? Stream.Null)) return;
            }
            return;
        }
        using var archive = ArchiveFactory.Open(path, new ReaderOptions { Password = password });
        var entries = archive.Entries.ToList(); // leer el índice entero de una vez: a medias, un RAR cifrado pierde la posición
        static Entry Map(IEntry e) => new(new(Normalize(e.Key), e.IsDirectory, e.IsDirectory ? -1 : e.Size, e.IsDirectory ? -1 : e.CompressedSize, e.LastModifiedTime ?? default, e.IsEncrypted), e.LinkTarget, (uint)e.Crc);
        if (!listOnly && (archive.IsSolid || archive.Type is ArchiveType.SevenZip))
        {
            // En un sólido, abrir entradas sueltas obliga a descomprimir desde el principio cada vez.
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry()) if (!visit(Map(reader.Entry), reader.OpenEntryStream)) return;
        }
        else foreach (var e in entries) if (!visit(Map(e), e.OpenEntryStream)) return;
    }

    static Stream Decompress(string path)
    {
        var file = File.OpenRead(path);
        try
        {
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".gz" or ".tgz" => new GZipStream(file, CompressionMode.Decompress),
                ".bz2" or ".tbz2" => new SharpCompress.Compressors.BZip2.BZip2Stream(file, SharpCompress.Compressors.CompressionMode.Decompress, true),
                ".xz" or ".txz" => new SharpCompress.Compressors.Xz.XZStream(file),
                _ => file,
            };
        }
        catch { file.Dispose(); throw; }
    }

    /// <param name="only">Rutas interiores (archivos o carpetas) que extraer; null extrae todo.</param>
    /// <param name="stripPrefix">Carpeta interior que se elimina de las rutas de salida.</param>
    /// <param name="allowBomb">El usuario ya ha confirmado que confía en un comprimido con una proporción sospechosa.</param>
    public static ExtractResult Extract(string path, string destination, IReadOnlyCollection<string>? only = null, string stripPrefix = "", string? password = null,
        bool allowBomb = false, IProgress<OpProgress>? progress = null, CancellationToken ct = default) => Guard(path, () =>
    {
        Directory.CreateDirectory(destination);
        var wanted = only?.Select(Normalize).ToArray();
        bool Wanted(string key) => wanted is null || wanted.Any(w => key.Equals(w, StringComparison.OrdinalIgnoreCase) || key.StartsWith(w + "/", StringComparison.OrdinalIgnoreCase));
        var prefix = stripPrefix.Length == 0 ? "" : Normalize(stripPrefix) + "/";
        long packed = Math.Max(1, new FileInfo(path).Length), done = 0;
        long total = IsTar(path) || IsSingleStream(path) ? 0 : List(path, password, ct).Where(i => !i.IsDirectory && Wanted(i.Key)).Sum(i => Math.Max(0, i.Size));
        long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(destination))!) is { IsReady: true } d ? d.AvailableFreeSpace : long.MaxValue;
        if (total > free) throw new IOException($"No hay espacio: hacen falta {Format.Size(total)} y quedan {Format.Size(free)}.");
        var zone = ReadZone(path);
        var skipped = new List<string>();
        var damaged = new List<string>();
        int files = 0;
        var buffer = new byte[256 * 1024];
        var last = Stopwatch.GetTimestamp();

        Visit(path, password, listOnly: false, (entry, open) =>
        {
            ct.ThrowIfCancellationRequested();
            var item = entry.Item;
            var key = item.Key;
            if (!Wanted(key)) return true;
            var relative = key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? key[prefix.Length..] : key;
            if (relative.Length == 0) return true;
            // Un enlace simbólico puede apuntar fuera del destino: no se crea nunca.
            if (ArchivePath.SafeTarget(destination, relative) is not { } target || !string.IsNullOrEmpty(entry.LinkTarget)) { skipped.Add(key); return true; }
            if (item.IsDirectory) { Directory.CreateDirectory(target); return true; }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            target = Unique.Path(target);
            var partial = target + ".nova-partial";
            uint crc = 0;
            try
            {
                using (var input = open())
                using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1))
                {
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, n);
                        crc = Crc32.Append(crc, buffer.AsSpan(0, n));
                        done += n;
                        // Se cuentan los bytes reales: las cabeceras de una bomba mienten.
                        if (!allowBomb && done > BombFloor && done / packed > BombRatio)
                            throw new ArchiveBombException($"«{Path.GetFileName(path)}» se expande más de {BombRatio} veces su tamaño. Podría ser una bomba de descompresión.");
                        if (Stopwatch.GetElapsedTime(last).TotalMilliseconds > 80) { last = Stopwatch.GetTimestamp(); progress?.Report(new(relative, done, total)); }
                    }
                }
                if (entry.Crc != 0 && !item.Encrypted && entry.Crc != crc) damaged.Add(key);
                File.Move(partial, target);
            }
            catch { File.Delete(partial); throw; }
            if (item.Modified.Year > 1980) File.SetLastWriteTime(target, item.Modified);
            if (zone is not null) WriteZone(target, zone);
            files++;
            return true;
        });
        progress?.Report(new("", done, Math.Max(total, done)));
        return new ExtractResult(files, skipped, damaged);
    });

    /// <summary>Extrae una sola entrada a la carpeta temporal para previsualizarla o abrirla.</summary>
    public static string ExtractToTemp(string archive, string inner, string? password = null, CancellationToken ct = default)
    {
        var dir = Path.Combine(AppPaths.Temp, "preview", Guid.NewGuid().ToString("N"));
        var parent = inner.Contains('/') ? inner[..inner.LastIndexOf('/')] : "";
        var result = Extract(archive, dir, [inner], parent, password, ct: ct);
        return result.Files == 1 ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories)[0] : throw new InvalidDataException("No se puede extraer ese elemento con seguridad.");
    }

    // Marca de "descargado de Internet": sin ella, SmartScreen no avisaría al abrir un ejecutable extraído.
    static byte[]? ReadZone(string path)
    {
        try { return File.ReadAllBytes(path + ":Zone.Identifier"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }
    static void WriteZone(string path, byte[] zone)
    {
        try { File.WriteAllBytes(path + ":Zone.Identifier", zone); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { } // FAT/exFAT no admite flujos alternativos
    }

    /// <summary>Crea .zip, .tar.gz o .7z según la extensión. El destino solo aparece cuando está completo.</summary>
    public static void Create(string output, IReadOnlyList<string> sources, CompressionLevel level = CompressionLevel.Optimal, IProgress<OpProgress>? progress = null, CancellationToken ct = default)
    {
        var partial = Path.Combine(Path.GetDirectoryName(output)!, $".nova-{Guid.NewGuid():N}{Path.GetExtension(output)}");
        try
        {
            if (output.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)) Create7z(partial, sources, ct);
            else
            {
                var files = Expand(sources).ToList();
                long total = files.Sum(f => f.Size), done = 0;
                void Report(string name, long size) { done += size; progress?.Report(new(name, done, total)); }
                using var stream = File.Create(partial);
                if (output.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || output.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
                {
                    using var gz = new GZipStream(stream, level);
                    using var tar = new TarWriter(gz, TarEntryFormat.Pax);
                    foreach (var f in files) { ct.ThrowIfCancellationRequested(); tar.WriteEntry(f.Path, f.Key); Report(f.Key, f.Size); }
                }
                else
                {
                    using var zip = new System.IO.Compression.ZipArchive(stream, ZipArchiveMode.Create);
                    foreach (var f in files) { AddToZip(zip, f, level, ct); Report(f.Key, f.Size); }
                }
            }
            File.Move(partial, output, overwrite: false);
        }
        catch { File.Delete(partial); throw; }
    }

    static void AddToZip(System.IO.Compression.ZipArchive zip, (string Path, string Key, long Size, bool Dir) f, CompressionLevel level, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (f.Dir) { zip.CreateEntry(f.Key + "/"); return; }
        var entry = zip.CreateEntry(f.Key, level);
        var date = File.GetLastWriteTime(f.Path);
        if (date.Year is >= 1980 and <= 2107) entry.LastWriteTime = date; // rango que admite el formato ZIP
        using var input = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var output = entry.Open();
        var buffer = new byte[256 * 1024];
        int n;
        while ((n = input.Read(buffer)) > 0) { ct.ThrowIfCancellationRequested(); output.Write(buffer, 0, n); }
    }

    static IEnumerable<(string Path, string Key, long Size, bool Dir)> Expand(IEnumerable<string> sources, string prefix = "")
    {
        foreach (var s in sources)
        {
            var name = prefix + Path.GetFileName(Path.TrimEndingDirectorySeparator(s));
            if (File.Exists(s)) { yield return (s, name, new FileInfo(s).Length, false); continue; }
            if (!Directory.Exists(s)) throw new FileNotFoundException($"Ya no existe: {s}", s);
            yield return (s, name, 0, true);
            foreach (var e in DirectoryLister.List(s, recursive: true))
                if ((e.Attributes & FileAttributes.ReparsePoint) == 0 || !e.IsDirectory)
                    yield return (e.Path, name + "/" + Path.GetRelativePath(s, e.Path).Replace('\\', '/'), Math.Max(0, e.Size), e.IsDirectory);
        }
    }

    static void Create7z(string output, IReadOnlyList<string> sources, CancellationToken ct)
    {
        // tar.exe (libarchive) viene con Windows y sabe escribir 7Z; ninguna biblioteca .NET mantenida lo hace.
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe")) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in new[] { "--format", "7zip", "-cf", output }) psi.ArgumentList.Add(a);
        foreach (var s in sources)
        {
            var clean = Path.TrimEndingDirectorySeparator(s);
            psi.ArgumentList.Add("-C"); psi.ArgumentList.Add(Path.GetDirectoryName(clean)!);
            psi.ArgumentList.Add("./" + Path.GetFileName(clean)); // "./" evita que un nombre con "-" o "@" se lea como opción
        }
        using var p = Process.Start(psi) ?? throw new IOException("No se pudo iniciar tar.exe.");
        using var reg = ct.Register(() => { try { p.Kill(); } catch (InvalidOperationException) { } });
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0) throw new IOException($"No se pudo crear el 7Z: {error.Trim()}");
    }

    /// <summary>Añade y elimina en un ZIP trabajando sobre una copia: si algo falla, el original no se toca.</summary>
    public static void UpdateZip(string path, IReadOnlyList<string>? add, IReadOnlyList<string>? remove, string inner = "", CancellationToken ct = default) => Guard<object?>(path, () =>
    {
        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) throw new IOException("Solo se pueden modificar comprimidos ZIP.");
        var copy = Path.Combine(Path.GetDirectoryName(path)!, $".nova-{Guid.NewGuid():N}.zip");
        try
        {
            File.Copy(path, copy);
            using (var zip = ZipFile.Open(copy, ZipArchiveMode.Update))
            {
                var gone = remove?.Select(Normalize).ToArray() ?? [];
                foreach (var e in zip.Entries.Where(e => gone.Any(g => Normalize(e.FullName).Equals(g, StringComparison.OrdinalIgnoreCase) || Normalize(e.FullName).StartsWith(g + "/", StringComparison.OrdinalIgnoreCase))).ToList()) e.Delete();
                foreach (var f in Expand(add ?? [], inner.Length == 0 ? "" : inner + "/"))
                {
                    if (!f.Dir) zip.GetEntry(f.Key)?.Delete();
                    AddToZip(zip, f, CompressionLevel.Optimal, ct);
                }
            }
            File.Replace(copy, path, null);
        }
        finally { File.Delete(copy); }
        return null;
    });

}

static class Crc32
{
    static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; })];
    public static uint Append(uint crc, ReadOnlySpan<byte> data)
    {
        crc = ~crc;
        foreach (var b in data) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }
}
