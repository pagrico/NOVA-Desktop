using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core.Files;

namespace Nova.App.Files;

/// <summary>Lo que comparten todas las filas de una carpeta abierta; al cambiar de carpeta se marca como muerto y se descartan sus iconos pendientes.</summary>
public sealed class FolderContext
{
    public bool Alive = true, Real = true, Thumbnails, ShowExtensions = true;
    public int Pixels = 48;
}

/// <summary>Fila de la lista. El icono se pide cuando WPF lo pinta: solo cuesta lo que se ve.</summary>
public sealed class FileItem(FileEntry entry, FolderContext context) : INotifyPropertyChanged
{
    public FileEntry Entry { get; } = entry;
    public string Path => Entry.Path;
    public bool IsFolder => Entry.IsDirectory;
    public string FullName => Entry.Name;
    public string Name => IsFolder || context.ShowExtensions ? Entry.Name : System.IO.Path.GetFileNameWithoutExtension(Entry.Name) is { Length: > 0 } n ? n : Entry.Name;
    public string Size => Format.Size(Bytes);
    long? measured;
    /// <summary>Tamaño del archivo, o el de la carpeta si ya se ha calculado; negativo si no se sabe.</summary>
    public long Bytes => measured ?? Entry.Size;
    public bool Measured => measured is not null;
    public void Measure(long bytes) { measured = bytes; Raise(nameof(Size)); }
    public string Packed => Entry.PackedSize < 0 ? "" : Format.Size(Entry.PackedSize);
    public string Ratio => Entry.PackedSize < 0 || Entry.Size <= 0 ? "" : $"{Math.Max(0, 100 - 100.0 * Entry.PackedSize / Entry.Size):0} %";
    public string Date => Entry.Modified.Year < 1981 ? "" : Entry.Modified.ToString("dd/MM/yyyy HH:mm");
    public string Kind => FileKinds.Label(FileKinds.Of(Entry.Name, IsFolder)) is var l && l != "Otro" ? IsFolder ? l : $"{l} {Entry.Extension.TrimStart('.').ToUpperInvariant()}" : Entry.Extension.TrimStart('.').ToUpperInvariant();
    public string Folder => System.IO.Path.GetDirectoryName(Entry.Path) ?? "";
    public bool IsCut { get; set { field = value; Raise(nameof(Fade)); } }
    public double Fade => IsCut ? 0.45 : Entry.IsHidden ? 0.6 : 1;

    ImageSource? icon; bool asked;
    public ImageSource? Icon
    {
        get
        {
            if (IsFolder) return FolderArt.Image;
            if (asked) return icon;
            asked = true;
            bool thumb = context.Thumbnails && FileKinds.Of(Entry.Name) is FileKind.Image or FileKind.Video or FileKind.Document;
            if (!thumb && (icon = Icons.Cached(Entry)) is not null) return icon;
            icon = Icons.Cached(Entry); // mientras llega la miniatura
            Icons.Request(Entry, context.Pixels, thumb, context.Real, () => context.Alive, i => Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { icon = i; Raise(nameof(Icon)); }));
            return icon;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Raise(string name) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>Carpeta dibujada con el color de acento del tema.</summary>
public static class FolderArt
{
    static ImageSource? cached;
    static FolderArt() => Theme.Changed += () => cached = null;
    public static ImageSource Image => cached ??= Draw();

    static DrawingImage Draw()
    {
        var a = ((SolidColorBrush)Application.Current.Resources["Accent"]).Color;
        Color Shade(double t) => Color.FromRgb((byte)Math.Clamp(a.R * t, 0, 255), (byte)Math.Clamp(a.G * t, 0, 255), (byte)Math.Clamp(a.B * t, 0, 255));
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new(0, 0, 48, 48))));
        g.Children.Add(new GeometryDrawing(new SolidColorBrush(Shade(0.62)), null, Geometry.Parse("M4,13 a4,4 0 0 1 4,-4 h10 a4,4 0 0 1 3,1.3 l2.6,2.7 h16.4 a4,4 0 0 1 4,4 v18 h-40 z")));
        g.Children.Add(new GeometryDrawing(new LinearGradientBrush(Shade(1.12), Shade(0.86), 90), null, new RectangleGeometry(new(4, 16, 40, 24), 4, 4)));
        g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), null, new RectangleGeometry(new(7, 18.5, 34, 1.2), 0.6, 0.6)));
        var image = new DrawingImage(g);
        image.Freeze();
        return image;
    }
}
