using System.IO;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.Core;
using Nova.Core.Files;
using Nova.Core.Quick;

namespace Nova.App.Quick;

public sealed record IndexedApp(string Name, string Folded, string Path);
public readonly record struct IndexedFile(string Name, string Folded, string Folder, bool IsFolder);

/// <summary>Índices en memoria para que el lanzador responda a cada tecla. Se rehacen al abrirlo si tienen más de 10 minutos.</summary>
static class Index
{
    const int MaxFiles = 150_000;
    public static IReadOnlyList<IndexedApp> Apps { get; private set; } = [];
    public static IReadOnlyList<IndexedFile> Files { get; private set; } = [];
    public static event Action? AppsRead;
    static DateTime built; static int busy;

    public static async Task RefreshAsync()
    {
        if (DateTime.Now - built < TimeSpan.FromMinutes(10) || Interlocked.Exchange(ref busy, 1) == 1) return;
        try { Apps = await Sta.Ask(ReadApps); AppsRead?.Invoke(); Files = await Task.Run(ReadFiles); built = DateTime.Now; }
        catch (Exception ex) { Log.Error("Índice del lanzador", ex); }
        finally { busy = 0; }
    }

    /// <summary>La carpeta virtual AppsFolder reúne programas clásicos y de la Tienda.</summary>
    static List<IndexedApp> ReadApps()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var list = new List<IndexedApp>();
        foreach (var i in shell.NameSpace("shell:AppsFolder").Items()) { string name = i.Name, path = i.Path; if (!name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Desinstalar", StringComparison.OrdinalIgnoreCase)) list.Add(new(name, Fuzzy.Fold(name), @"shell:AppsFolder\" + path)); }
        return list;
    }

    static List<IndexedFile> ReadFiles()
    {
        var list = new List<IndexedFile>(); var folder = ""; // un solo texto por carpeta, no uno por archivo
        foreach (var root in KnownFolders.All.Select(k => k.Path).Concat(App.Settings.Files.Favorites).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var e in DirectoryLister.List(root, recursive: true, skip: ["node_modules", ".git", "obj"]))
            {
                if (e.IsHidden) continue;
                var dir = Path.GetDirectoryName(e.Path.AsSpan()); if (!dir.SequenceEqual(folder)) folder = dir.ToString();
                list.Add(new(e.Name, Fuzzy.Fold(e.Name), folder, e.IsDirectory));
                if (list.Count >= MaxFiles) return list;
            }
        list.TrimExcess();
        return list;
    }
}
