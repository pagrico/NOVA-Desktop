using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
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
        try { Apps = await Sta.Run(ReadApps); AppsRead?.Invoke(); Files = await Task.Run(ReadFiles); built = DateTime.Now; }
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

/// <param name="Image">En PNG: una captura 4K sin comprimir ocupa 33 MB.</param>
public sealed record Clip(string Text, Task<byte[]>? Image, string[]? Files, DateTime When) { public bool Pinned { get; set; } }

/// <summary>Historial del portapapeles. Solo en memoria: nunca se escribe en disco ni sale del equipo.</summary>
static class ClipboardHistory
{
    public static List<Clip> Items { get; } = [];

    public static void Capture()
    {
        if (!App.Settings.ClipboardHistory) return;
        try
        {
            var data = Clipboard.GetDataObject();
            // Los gestores de contraseñas marcan así lo que no debe guardarse.
            if (data is null || data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore") || data.GetData("CanIncludeInClipboardHistory") is MemoryStream { Length: >= 4 } m && m.ReadByte() == 0) return;
            Clip? clip = null;
            if (Clipboard.ContainsFileDropList()) { var f = Clipboard.GetFileDropList().Cast<string>().ToArray(); clip = new(string.Join(", ", f.Select(Path.GetFileName)), null, f, DateTime.Now); }
            else if (Clipboard.ContainsText()) { var t = Clipboard.GetText(); if (string.IsNullOrWhiteSpace(t) || t.Length > 1_000_000) return; clip = new(t, null, null, DateTime.Now); }
            else if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } i && (long)i.PixelWidth * i.PixelHeight < 9_000_000) { i.Freeze(); clip = new($"Imagen {i.PixelWidth} × {i.PixelHeight}", Task.Run(() => Pack(i)), null, DateTime.Now); }
            if (clip is null) return;
            if (Items.FirstOrDefault(c => c.Image is null && clip.Image is null && c.Text == clip.Text) is { } same) { clip.Pinned = same.Pinned; Items.Remove(same); }
            Items.Insert(0, clip);
            int images = 0; Items.RemoveAll(c => !c.Pinned && c.Image is not null && ++images > 8);
            while (Items.Count(c => !c.Pinned) > 60) Items.Remove(Items.Last(c => !c.Pinned));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or OutOfMemoryException or ArgumentException) { } // otro programa lo tiene abierto
    }

    public static void Put(Clip c)
    {
        try
        {
            if (c.Image is not null) Clipboard.SetImage(Unpack(c.Image.Result)); // solo espera si se acaba de copiar
            else if (c.Files is not null) { var l = new StringCollection(); l.AddRange(c.Files); Clipboard.SetFileDropList(l); }
            else Clipboard.SetText(c.Text);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or AggregateException) { Log.Error("Portapapeles ocupado", ex); }
    }

    internal static byte[] Pack(BitmapSource image) { using var s = new MemoryStream(); new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } }.Save(s); return s.ToArray(); }
    internal static BitmapSource Unpack(byte[] png) => BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
}
