using System.Text.Json;
using Nova.Core.Files;

namespace Nova.Core.Tools;

public sealed record MoveStep(string From, string To);

/// <summary>Ordena los archivos sueltos de una carpeta. Siempre se puede deshacer: cada tanda queda anotada en disco.</summary>
public static class Organizer
{
    static string Journal => Path.Combine(AppPaths.Data, "organizado.json");

    static string FolderFor(FileKind kind) => kind switch
    {
        FileKind.Image => "Imágenes", FileKind.Video => "Vídeos", FileKind.Audio => "Audio", FileKind.Document => "Documentos",
        FileKind.Code => "Código", FileKind.Archive => "Comprimidos", FileKind.App => "Aplicaciones", _ => "Otros",
    };

    public static List<MoveStep> Plan(string folder, IReadOnlyList<OrganizeRule> rules, bool onlyRules = false, bool keepShortcuts = true)
    {
        var steps = new List<MoveStep>();
        foreach (var e in DirectoryLister.List(folder))
        {
            if (e.IsDirectory || e.IsHidden || e.Extension is ".crdownload" or ".part" or ".tmp" or ".partial") continue;
            if (keepShortcuts && e.Extension is ".lnk" or ".url") continue;
            var rule = rules.FirstOrDefault(r => r.Destination.Length > 0 && r.Extensions.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Any(x => "." + x.TrimStart('.', '*').ToLowerInvariant() == e.Extension));
            if (rule is null && onlyRules) continue;
            var dest = rule is not null ? Environment.ExpandEnvironmentVariables(rule.Destination) : Path.Combine(folder, FolderFor(FileKinds.Of(e.Name)));
            if (!Path.IsPathFullyQualified(dest) || string.Equals(Path.TrimEndingDirectorySeparator(dest), Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase)) continue;
            steps.Add(new(e.Path, Path.Combine(dest, e.Name)));
        }
        return steps;
    }

    /// <returns>Movidos y errores. Un archivo en uso se queda donde está.</returns>
    public static (List<MoveStep> Moved, List<string> Errors) Apply(IEnumerable<MoveStep> plan)
    {
        var moved = new List<MoveStep>(); var errors = new List<string>();
        foreach (var step in plan)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(step.To)!);
                var to = Unique.Path(step.To);
                File.Move(step.From, to);
                moved.Add(new(step.From, to));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add($"{Path.GetFileName(step.From)}: {ex.Message}"); }
        }
        if (moved.Count > 0) { var all = Read(); all.Add(moved); Write(all.TakeLast(20).ToList()); }
        return (moved, errors);
    }

    public static bool CanUndo => Read().Count > 0;

    public static (int Restored, List<string> Errors) UndoLast()
    {
        var all = Read();
        if (all.Count == 0) return (0, []);
        int ok = 0; var errors = new List<string>(); var remaining = new List<MoveStep>();
        foreach (var step in all[^1])
        {
            if (!File.Exists(step.To)) { errors.Add($"{Path.GetFileName(step.To)}: ya no está donde se dejó"); continue; }
            try { Directory.CreateDirectory(Path.GetDirectoryName(step.From)!); File.Move(step.To, Unique.Path(step.From)); ok++; RemoveIfEmpty(Path.GetDirectoryName(step.To)!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add($"{Path.GetFileName(step.To)}: {ex.Message}"); remaining.Add(step); }
        }
        all.RemoveAt(all.Count - 1);
        if (remaining.Count > 0) all.Add(remaining);
        Write(all);
        return (ok, errors);
    }

    static void RemoveIfEmpty(string dir) { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }

    static List<List<MoveStep>> Read()
    {
        try { return File.Exists(Journal) ? JsonSerializer.Deserialize<List<List<MoveStep>>>(File.ReadAllText(Journal)) ?? [] : []; }
        catch (Exception ex) when (ex is JsonException or IOException) { Log.Error("Historial de organización", ex); return []; }
    }
    static void Write(List<List<MoveStep>> all) { Directory.CreateDirectory(AppPaths.Data); File.WriteAllText(Journal, JsonSerializer.Serialize(all)); }
}
