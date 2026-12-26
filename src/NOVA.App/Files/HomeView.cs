using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Nova.App.Ui;
using Nova.Core.Files;

namespace Nova.App.Files;

public static class KnownFolders
{
    static string P(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    public static string Downloads => Path.Combine(P(Environment.SpecialFolder.UserProfile), "Downloads");
    public static (string Name, string Path, string Glyph)[] All { get; } =
    [
        ("Escritorio", P(Environment.SpecialFolder.DesktopDirectory), "\uE7F4"), ("Descargas", Downloads, "\uE896"), ("Documentos", P(Environment.SpecialFolder.MyDocuments), "\uE8A5"),
        ("Imágenes", P(Environment.SpecialFolder.MyPictures), "\uEB9F"), ("Vídeos", P(Environment.SpecialFolder.MyVideos), "\uE714"), ("Música", P(Environment.SpecialFolder.MyMusic), "\uE8D6"),
    ];
}

/// <summary>Pantalla de inicio del explorador: carpetas, unidades y recientes.</summary>
static class HomeView
{
    public static UIElement Build(FilePane pane)
    {
        var root = new StackPanel { Margin = new(18, 10, 18, 24), MaxWidth = 1200 };
        int h = DateTime.Now.Hour;
        var hello = Make.Text(h is >= 6 and < 13 ? "Buenos días" : h is >= 13 and < 21 ? "Buenas tardes" : "Buenas noches", 28, bold: true);
        hello.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        root.Children.Add(hello);
        root.Children.Add(Section("Acceso rápido"));
        var quick = new WrapPanel { Margin = new(-5, 0, -5, 0) };
        foreach (var (name, path, glyph) in KnownFolders.All) if (Directory.Exists(path)) quick.Children.Add(Tile(pane, name, path, glyph));
        foreach (var f in App.Settings.Files.Favorites) quick.Children.Add(Tile(pane, Path.GetFileName(f) is { Length: > 0 } n ? n : f, f, "\uE734"));
        root.Children.Add(quick);

        root.Children.Add(Section("Unidades"));
        var drives = new WrapPanel { Margin = new(-5, 0, -5, 0) };
        root.Children.Add(drives);
        _ = FillDrives(pane, drives);

        var recent = App.Settings.Files.Recent;
        if (recent.Count > 0)
        {
            root.Children.Add(Section("Recientes"));
            var list = new StackPanel();
            root.Children.Add(Make.Card(list, new(6)));
            foreach (var r in recent.Take(8))
            {
                var row = Make.Button("", () => Open(pane, r), "");
                row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                System.Windows.Automation.AutomationProperties.SetName(row, r);
                var icon = Make.Glyph(Path.HasExtension(r) ? "\uE8A5" : "\uE8B7", 15, "Accent"); icon.Width = 30;
                var where = Make.Text(Path.GetDirectoryName(r) ?? "", 12, dim: true); where.Margin = new(14, 0, 0, 0);
                row.Content = Make.Row(4, icon, Make.Text(Path.GetFileName(r) is { Length: > 0 } n ? n : r), where);
                list.Children.Add(row);
            }
        }
        return Make.Scroll(root);
    }

    static async void Open(FilePane pane, string path) { if (await Nova.Core.NetPath.FolderExists(path) || Nova.Core.Archives.ArchivePath.HasArchiveExtension(path)) pane.Navigate(path); else Launch.Open(path); }

    static TextBlock Section(string text) { var t = Make.Text(text, 14, bold: true); t.Margin = new(0, 24, 0, 10); return t; }

    static Button Tile(FilePane pane, string name, string path, string glyph)
    {
        var g = Make.Glyph(glyph, 20, "Accent"); g.Margin = new(0, 0, 12, 0);
        var b = Make.Button(name, () => pane.Navigate(path));
        b.Content = Make.Row(0, g, Make.Text(name, 13.5));
        b.Width = 176; b.Height = 54; b.Margin = new(5); b.HorizontalContentAlignment = HorizontalAlignment.Left;
        pane.AcceptDrop(b, () => path);
        return b;
    }

    static async Task FillDrives(FilePane pane, WrapPanel host)
    {
        // Una unidad de red caída tarda segundos en responder: nunca en el hilo de la interfaz.
        var drives = await Task.Run(() => DriveInfo.GetDrives().Select(d => { try { return d.IsReady ? (d.Name, Label: d.VolumeLabel, d.TotalSize, Free: d.AvailableFreeSpace, d.DriveType) : default; } catch (IOException) { return default; } }).Where(d => d.Name is not null).ToList());
        foreach (var d in drives)
        {
            double used = 100.0 * (d.TotalSize - d.Free) / Math.Max(1, d.TotalSize);
            var kind = d.DriveType switch { DriveType.Removable => "Extraíble", DriveType.Network => "Red", DriveType.CDRom => "Disco óptico", _ => "Disco local" };
            var bar = new ProgressBar { Value = used, Height = 6, Margin = new(0, 10, 0, 8) };
            if (used > 90) bar.Foreground = System.Windows.Media.Brushes.IndianRed;
            var g = Make.Glyph(d.DriveType switch { DriveType.Removable => "\uE88E", DriveType.Network => "\uE968", _ => "\uEDA2" }, 20, "Accent");
            var b = Make.Button(d.Name, () => pane.Navigate(d.Name));
            b.Content = Make.Column(0, Make.Row(12, g, Make.Text($"{(d.Label.Length > 0 ? d.Label : kind)} ({d.Name.TrimEnd('\\')})", 13.5, bold: true)), bar, Make.Text($"{Format.Size(d.Free)} libres de {Format.Size(d.TotalSize)}", 12, dim: true));
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Width = 268; b.Padding = new(16, 14, 16, 14); b.Margin = new(5);
            b.ContextMenu = Make.Menu(Make.Item("Analizar espacio", () => new Tools.SpaceWindow(d.Name).Show(), "\uE9D9"), Make.Item("Propiedades", () => Launch.Properties(d.Name), "\uE946"));
            pane.AcceptDrop(b, () => d.Name);
            host.Children.Add(b);
        }
    }
}
