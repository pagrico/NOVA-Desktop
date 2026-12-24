using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova.Core.Files;

namespace Nova.App.Shell;

/// <summary>Iconos y miniaturas fuera del hilo de la interfaz. Windows ya guarda su caché de miniaturas en disco; aquí se cachean los iconos por extensión y, un rato, los que siguen en pantalla.</summary>
static class Icons
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out nint bitmap); }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO { public nint hIcon; public int iIcon; public uint attrs; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int size, w, h; public short planes, bits; public int comp, image, x, y, used, important; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int type, w, h, stride; public short planes, bpp; public nint bits; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, nint pbc, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory f);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern nint SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, int size, uint flags);
    [DllImport("shell32.dll")] static extern int SHGetImageList(int which, in Guid riid, out nint list);
    [DllImport("comctl32.dll")] static extern nint ImageList_GetIcon(nint list, int i, int flags);
    [DllImport("gdi32.dll")] static extern int GetObject(nint h, int n, out BITMAP b);
    [DllImport("gdi32.dll")] static extern int GetDIBits(nint dc, nint bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("user32.dll")] static extern nint GetDC(nint h);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint h, nint dc);

    static readonly ConcurrentDictionary<string, ImageSource?> ByExtension = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> OwnIcon = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".msi", ".cur", ".scr" };

    // Pila, no cola: al desplazarse deprisa interesa lo que se ve ahora, no lo que ya pasó.
    static readonly BlockingCollection<Action> Work = new(new ConcurrentStack<Action>());

    static Icons()
    {
        for (int i = 0; i < 4; i++)
        {
            var t = new Thread(() => { ForExtension(".txt"); foreach (var a in Work.GetConsumingEnumerable()) try { a(); } catch (Exception ex) { Core.Log.Error("Miniatura", ex); } }) { IsBackground = true, Name = "NOVA miniaturas", Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }

    public static ImageSource? Cached(FileEntry e) => !e.IsDirectory && !OwnIcon.Contains(e.Extension) && ByExtension.TryGetValue(e.Extension, out var i) ? i : null;

    /// <param name="stillWanted">Se consulta justo antes de trabajar; si la carpeta cambió, no se lee nada.</param>
    public static void Request(FileEntry e, int pixels, bool thumbnail, bool real, Func<bool> stillWanted, Action<ImageSource> ready) => Work.Add(() =>
    {
        if (!stillWanted()) return;
        ImageSource? image = null;
        bool own = OwnIcon.Contains(e.Extension);
        if (real && (thumbnail || own)) image = FromPath(e.Path, pixels, iconOnly: own);
        image ??= ForExtension(e.Extension);
        if (image is not null) ready(image);
    });

    // Al rehacer el dock o el menú, sus iconos ya están: salen al momento y sin parpadeo. Caducan por si la aplicación se actualiza.
    static readonly ConcurrentDictionary<(string Path, int Pixels), (WeakReference<ImageSource> Image, long Until)> Shown = new();

    public static Task<ImageSource?> LoadAsync(string path, int pixels, bool iconOnly = true)
    {
        if (Core.WebLinks.IsWeb(path)) return WebIcons.LoadAsync(path);
        if (iconOnly && Shown.TryGetValue((path, pixels), out var s) && Environment.TickCount64 < s.Until && s.Image.TryGetTarget(out var known)) return Task.FromResult<ImageSource?>(known);
        var tcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Work.Add(() => { try { var image = FromPath(path, pixels, iconOnly); if (iconOnly && image is not null) Keep((path, pixels), image); tcs.SetResult(image); } catch (Exception ex) { Core.Log.Error($"Icono {path}", ex); tcs.SetResult(null); } });
        return tcs.Task;
    }

    /// <summary>La miniatura de una foto, un vídeo o la carátula de una canción; null si Windows no tiene ninguna, en vez del icono del programa.</summary>
    public static Task<ImageSource?> ThumbnailAsync(string path, int pixels)
    {
        var tcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Work.Add(() => { try { tcs.SetResult(FromPath(path, pixels, false, only: true)); } catch (Exception ex) { Core.Log.Error("Miniatura", ex); tcs.SetResult(null); } });
        return tcs.Task;
    }

    static void Keep((string, int) key, ImageSource image)
    {
        if (Shown.Count > 500) foreach (var (k, s) in Shown) if (Environment.TickCount64 >= s.Until || !s.Image.TryGetTarget(out _)) Shown.TryRemove(k, out _);
        Shown[key] = (new(image), Environment.TickCount64 + 600_000);
    }

    static BitmapSource? FromPath(string path, int pixels, bool iconOnly, bool only = false)
    {
        if (SHCreateItemFromParsingName(path, 0, typeof(IShellItemImageFactory).GUID, out var factory) != 0) return null;
        try
        {
            if (factory.GetImage(new SIZE { W = pixels, H = pixels }, iconOnly ? 0x4 : only ? 0x8 : 0x0, out var bmp) != 0) return null;
            try { return FromBitmap(bmp); } finally { Native.DeleteObject(bmp); }
        }
        finally { Marshal.ReleaseComObject(factory); }
    }

    static BitmapSource? FromBitmap(nint bmp)
    {
        if (GetObject(bmp, Marshal.SizeOf<BITMAP>(), out var b) == 0 || b.w <= 0 || b.h <= 0) return null;
        var info = new BITMAPINFOHEADER { size = 40, w = b.w, h = -b.h, planes = 1, bits = 32 };
        var bits = new byte[b.w * b.h * 4];
        var dc = GetDC(0);
        try { if (GetDIBits(dc, bmp, 0, (uint)b.h, bits, ref info, 0) == 0) return null; } finally { ReleaseDC(0, dc); }
        bool alpha = false;
        for (int i = 3; i < bits.Length; i += 4) if (bits[i] != 0) { alpha = true; break; }
        var image = BitmapSource.Create(b.w, b.h, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, bits, b.w * 4);
        image.Freeze();
        return image;
    }

    static readonly Lock SystemList = new();

    static ImageSource? ForExtension(string ext)
    {
        if (ByExtension.TryGetValue(ext, out var known)) return known;
        // De uno en uno: Windows falla si varios hilos estrenan a la vez su lista de iconos; por eso cada hilo empieza pasando por aquí. Un fallo no se guarda, para reintentarlo.
        lock (SystemList) return ByExtension.TryGetValue(ext, out known) ? known : ReadIcon(ext) is { } icon ? ByExtension[ext] = icon : null;
    }

    static ImageSource? ReadIcon(string ext)
    {
        var info = new SHFILEINFO();
        // USEFILEATTRIBUTES: basta la extensión, no se toca el disco. Sirve también para archivos dentro de un ZIP.
        if (SHGetFileInfo("x" + ext, 0x80, ref info, Marshal.SizeOf<SHFILEINFO>(), 0x4000 | 0x10) == 0) return null;
        if (SHGetImageList(2, new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), out var list) != 0) return null;
        try
        {
            var icon = ImageList_GetIcon(list, info.iIcon, 1);
            if (icon == 0) return null;
            try { var s = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); return s; }
            finally { Native.DestroyIcon(icon); }
        }
        finally { Marshal.Release(list); }
    }

    public static string TypeName(string extension)
    {
        var info = new SHFILEINFO();
        return SHGetFileInfo("x" + extension, 0x80, ref info, Marshal.SizeOf<SHFILEINFO>(), 0x400 | 0x10) != 0 ? info.type : extension;
    }
}
