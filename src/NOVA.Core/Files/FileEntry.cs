using System.IO.Enumeration;
using System.Runtime.InteropServices;

namespace Nova.Core.Files;

public sealed record FileEntry(string Path, string Name, bool IsDirectory, long Size, DateTime Modified, FileAttributes Attributes, long PackedSize = -1)
{
    public string Extension => IsDirectory ? "" : System.IO.Path.GetExtension(Name).ToLowerInvariant();
    public bool IsHidden => (Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
}

public static class DirectoryLister
{
    /// <summary>Una sola pasada por el directorio: tamaño y fechas llegan con el nombre, sin consultas extra al disco.</summary>
    /// <param name="skip">Carpetas en las que no se entra.</param>
    public static IEnumerable<FileEntry> List(string path, bool recursive = false, string[]? skip = null) =>
        new FileSystemEnumerable<FileEntry>(path, ToEntry, new EnumerationOptions
        {
            // En el nivel superior un "acceso denegado" debe verse; en recursivo se salta esa carpeta.
            IgnoreInaccessible = recursive,
            RecurseSubdirectories = recursive,
            AttributesToSkip = 0,
        })
        {
            // No seguir uniones ni enlaces: evita ciclos y contar dos veces.
            ShouldRecursePredicate = (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0 && !Skipped(e.FileName, skip),
        };

    static bool Skipped(ReadOnlySpan<char> name, string[]? skip)
    {
        foreach (var s in skip ?? []) if (name.Equals(s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static FileEntry ToEntry(ref FileSystemEntry e) =>
        new(e.ToFullPath(), e.FileName.ToString(), e.IsDirectory, e.IsDirectory ? -1 : e.Length, e.LastWriteTimeUtc.LocalDateTime, e.Attributes);
}

/// <summary>El mismo orden natural que usa Windows: "foto2" antes que "foto10".</summary>
public sealed partial class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int StrCmpLogicalW(string a, string b);
    public int Compare(string? a, string? b) => StrCmpLogicalW(a ?? "", b ?? "");
}

public enum FileKind { Folder, Image, Video, Audio, Document, Code, Archive, App, Other }

public static class FileKinds
{
    static readonly Dictionary<string, FileKind> Map = Build();

    static Dictionary<string, FileKind> Build()
    {
        var map = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind kind, string exts) { foreach (var e in exts.Split(' ')) map["." + e] = kind; }
        Add(FileKind.Image, "png jpg jpeg webp gif bmp svg ico tif tiff heic heif avif raw cr2 nef psd");
        Add(FileKind.Video, "mp4 mkv avi mov wmv webm m4v mpg mpeg flv ts");
        Add(FileKind.Audio, "mp3 wav flac m4a ogg opus wma aac aiff mid");
        Add(FileKind.Document, "pdf doc docx xls xlsx ppt pptx odt ods odp rtf txt md csv epub log tex dwg dxf");
        Add(FileKind.Code, "cs js mjs jsx tsx json xml html htm css scss sql py java yml yaml c h cpp hpp rs go rb php sh ps1 bat cmd ini toml xaml csproj sln slnx kt swift lua vue");
        Add(FileKind.Archive, "zip rar 7z tar gz bz2 xz tgz tbz2 txz iso cab");
        Add(FileKind.App, "exe msi msix appx lnk url");
        return map;
    }

    public static FileKind Of(string name, bool isDirectory = false) =>
        isDirectory ? FileKind.Folder : Map.GetValueOrDefault(Path.GetExtension(name), FileKind.Other);

    public static string Label(FileKind kind) => kind switch
    {
        FileKind.Folder => "Carpeta", FileKind.Image => "Imagen", FileKind.Video => "Vídeo", FileKind.Audio => "Audio",
        FileKind.Document => "Documento", FileKind.Code => "Código", FileKind.Archive => "Comprimido", FileKind.App => "Aplicación", _ => "Otro",
    };
}

public static class Format
{
    static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];
    public static string Size(long bytes)
    {
        if (bytes < 0) return "";
        double v = bytes; int u = 0;
        while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        return u == 0 ? $"{bytes} B" : $"{v:0.#} {Units[u]}";
    }
}

public static class Unique
{
    /// <summary>"foto.jpg" → "foto (2).jpg" si ya existe.</summary>
    public static string Path(string path)
    {
        if (!Exists(path)) return path;
        var dir = System.IO.Path.GetDirectoryName(path)!;
        var stem = System.IO.Path.GetFileNameWithoutExtension(path);
        var ext = System.IO.Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var candidate = System.IO.Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!Exists(candidate)) return candidate;
        }
    }
    static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
}
