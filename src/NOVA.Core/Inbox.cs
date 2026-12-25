using Nova.Core.Files;

namespace Nova.Core;

/// <summary>El buzón del móvil: una carpeta de la nube de la que se recoge lo que va llegando.</summary>
public static class Inbox
{
    public const string Folder = "NOVA Móvil";
    const string Part = ".nova-parte";
    // Los documentos propios de Google son solo un enlace: sacarlos de la nube los dejaría inservibles.
    static readonly HashSet<string> Leave = new(StringComparer.OrdinalIgnoreCase) { ".gdoc", ".gsheet", ".gslides", ".gform", ".gdraw", ".gmap", ".gsite", ".gscript", ".gjam", ".glink", ".gshortcut", ".lnk", ".tmp", ".part", ".partial", ".crdownload" };

    /// <summary>Lo que ya se puede recoger: lo que sigue igual que en la mirada anterior, para no llevarse nada a medio subir.</summary>
    /// <param name="seen">Lo que se vio la última vez; se pone al día aquí.</param>
    public static List<string> Ready(string folder, Dictionary<string, (long Size, DateTime Written)> seen)
    {
        var now = new DirectoryInfo(folder).EnumerateFiles().Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && !f.Name.StartsWith('.') && !f.Name.StartsWith("~$") && !Leave.Contains(f.Extension)).ToDictionary(f => f.FullName, f => (Size: f.Length, Written: f.LastWriteTimeUtc));
        var ready = now.Where(f => seen.TryGetValue(f.Key, out var before) && before == f.Value).OrderBy(f => f.Value.Written).Select(f => f.Key).ToList();
        seen.Clear(); foreach (var (path, state) in now) seen[path] = state; return ready;
    }

    /// <summary>Lo trae a <paramref name="to"/> y lo quita del buzón. El original no se borra hasta tener la copia entera; si algo falla, se queda donde estaba.</summary>
    /// <returns>Dónde ha quedado.</returns>
    public static string Take(string file, string to)
    {
        Directory.CreateDirectory(to); var part = Path.Combine(to, Path.GetFileName(file) + Part); string? made = null;
        try
        {
            using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) // si aún lo están escribiendo, falla y se vuelve a probar
            { using var copy = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20); from.CopyTo(copy, 1 << 20); if (copy.Length != from.Length) throw new IOException("El archivo cambió mientras se copiaba."); copy.Flush(true); }
            File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(file)); var target = Unique.Path(Path.Combine(to, Path.GetFileName(file))); File.Move(part, target); made = target; File.Delete(file); return target;
        }
        catch { File.Delete(part); if (made is not null && File.Exists(file)) File.Delete(made); throw; } // sin esto, un buzón que no deja borrar llenaría el disco de copias
    }
    /// <summary>Guardar lo recibido dentro del propio buzón lo recogería una y otra vez.</summary>
    public static bool Overlaps(string inbox, string to) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(inbox)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase);
}
