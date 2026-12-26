using System.Net;

namespace Nova.Core;

/// <summary>Una carpeta o un equipo de la red que se quiere tener a mano.</summary>
public sealed class ConnectPlace { public string Name { get; set; } = ""; public string Path { get; set; } = ""; }
public sealed class ConnectSettings
{
    public List<ConnectPlace> Places { get; set; } = [];
    /// <summary>La carpeta de la nube donde el móvil deja archivos; vacía si no se usa.</summary>
    public string Inbox { get; set; } = "";
    /// <summary>Dónde se guarda lo que llega; vacía, en Descargas.</summary>
    public string InboxTo { get; set; } = "";
}

public static class NetPath
{
    /// <summary>De lo que se escribe («nas\fotos», «smb://nas/fotos», «192.168.1.5») a una ruta de red. Las carpetas de este equipo se dejan igual. null si no es ni una cosa ni la otra.</summary>
    public static string? Normalize(string text)
    {
        var t = text.Trim().Trim('"'); if (t.Length >= 3 && char.IsAsciiLetter(t[0]) && t[1] == ':' && t[2] is '\\' or '/') return Path.TrimEndingDirectorySeparator(t.Replace('/', '\\'));
        foreach (var scheme in new[] { "smb:", "file:" }) if (t.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) t = t[scheme.Length..]; if (t.Contains(':')) return null; // ftp:, http:… no se abren como carpeta
        var parts = t.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries); if (parts.Length == 0 || parts[0].Any(c => !char.IsLetterOrDigit(c) && c is not ('-' or '.' or '_')) || parts[0].All(c => c == '.')) return null;
        return parts.Skip(1).Any(p => p.IndexOfAny(['<', '>', '"', '|', '?', '*']) >= 0 || p is "." or "..") ? null : @"\\" + string.Join('\\', parts);
    }
    public static bool IsNetwork(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\.\", StringComparison.Ordinal);
    /// <summary>Preguntar por una carpeta de red apagada tarda decenas de segundos: nunca desde el hilo de la interfaz.</summary>
    public static bool Slow(string path) => IsNetwork(path) || path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]) && new DriveInfo(path[..1]).DriveType == DriveType.Network;
    /// <summary>Al momento si es de este equipo; si es de la red, sin parar la interfaz.</summary>
    public static Task<bool> FolderExists(string path) => Slow(path) ? Task.Run(() => Directory.Exists(path)) : Task.FromResult(Directory.Exists(path));
    public static string Host(string path) => IsNetwork(path) ? path[2..].Split('\\')[0] : "";
    /// <summary>«\\equipo», sin carpeta: hay que preguntarle qué comparte.</summary>
    public static bool IsHost(string path) => IsNetwork(path) && !path[2..].Contains('\\');

    /// <summary>Las direcciones de la misma red. En las muy grandes, solo las 254 de alrededor: preguntar a miles sería abusar.</summary>
    public static IEnumerable<IPAddress> Neighbours(IPAddress mine, int prefix)
    {
        prefix = Math.Clamp(prefix < 22 ? 24 : prefix, 22, 30); var b = mine.GetAddressBytes(); uint me = (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]), size = 1u << 32 - prefix, first = me & ~(size - 1);
        for (uint i = 1; i < size - 1; i++) { uint a = first + i; yield return new([(byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a]); }
    }
}
