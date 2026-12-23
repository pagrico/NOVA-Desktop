namespace Nova.Core.Archives;

/// <summary>Una ruta como <c>D:\cosas.zip\fotos\a.png</c> se divide en archivo real y ruta interior.</summary>
public static class ArchivePath
{
    static readonly string[] Extensions = [".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz", ".tgz", ".tbz2", ".txz", ".cbz", ".cbr", ".jar", ".nupkg"];

    public static bool HasArchiveExtension(string name) => Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    public static bool TrySplit(string path, out string archive, out string inner)
    {
        for (var p = path.TrimEnd('\\', '/'); !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
        {
            if (HasArchiveExtension(p) && File.Exists(p))
            {
                archive = p;
                inner = path[p.Length..].Trim('\\', '/').Replace('\\', '/');
                return true;
            }
        }
        archive = inner = "";
        return false;
    }

    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Destino seguro dentro de <paramref name="root"/>, o null si la entrada intenta escapar (Zip Slip) o usa un nombre peligroso.</summary>
    public static string? SafeTarget(string root, string key)
    {
        key = key.Replace('\\', '/');
        if (key.StartsWith('/') || key.Contains(':') || key.Contains('\0')) return null;
        var parts = key.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        if (parts.Length == 0) return null;
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == "..") return null;
            // Windows ignora puntos y espacios finales: "CON ." es CON.
            var clean = string.Concat(parts[i].Select(c => c < 32 || "<>\"|?*".Contains(c) ? '_' : c)).TrimEnd('.', ' ');
            if (clean.Length == 0 || Reserved.Contains(clean.Split('.')[0].TrimEnd())) return null;
            parts[i] = clean;
        }
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(fullRoot, Path.Combine(parts)));
        return full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
