using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Nova.Core;

namespace Nova.App.Shell;

[ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDesktopWallpaper
{
    void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor);
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
    uint GetMonitorDevicePathCount();
    [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out RECT rect);
    void SetBackgroundColor(uint color);
    uint GetBackgroundColor();
    void SetPosition(int position);
}

/// <summary>Cambios sobre el escritorio de Windows. Todos guardan antes el estado original y se pueden revertir.</summary>
static class DesktopShell
{
    /// <summary>Ventana que contiene los iconos; cuelga de Progman o de un WorkerW según la versión de Windows.</summary>
    public static nint IconHost()
    {
        var view = Native.FindWindowEx(Native.FindWindow("Progman", null), 0, "SHELLDLL_DefView", null);
        if (view != 0) return view;
        for (nint w = 0; (w = Native.FindWindowEx(0, w, "WorkerW", null)) != 0;)
            if ((view = Native.FindWindowEx(w, 0, "SHELLDLL_DefView", null)) != 0) return view;
        return 0;
    }

    public static bool IconsHidden
    {
        get { var list = Native.FindWindowEx(IconHost(), 0, "SysListView32", null); return list != 0 && !Native.IsWindowVisible(list); }
        set
        {
            var host = IconHost();
            // Es el mismo comando que «Ver → Mostrar iconos del escritorio»: no toca ni un archivo.
            if (host != 0 && IconsHidden != value) Native.SendMessageTimeout(host, Native.WM_COMMAND, 0x7402, 0, 2, 2000, out _);
        }
    }

    public static bool TaskbarAutoHide
    {
        get { var d = Bar(); return ((int)Native.SHAppBarMessage(4, ref d) & 1) != 0; }
        set { if (TaskbarAutoHide == value) return; var d = Bar(); d.lParam = value ? 1 : 0; Native.SHAppBarMessage(0xA, ref d); }
    }
    static Native.APPBARDATA Bar() => new() { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = Native.FindWindow("Shell_TrayWnd", null) };

    public static IDesktopWallpaper Wallpaper() => (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD"))!)!;

    public static List<(string Id, RECT Bounds)> Monitors()
    {
        var w = Wallpaper(); var list = new List<(string, RECT)>();
        for (uint i = 0; i < w.GetMonitorDevicePathCount(); i++)
        {
            var id = w.GetMonitorDevicePathAt(i);
            if (w.GetMonitorRECT(id, out var r) == 0 && r.Width > 0) list.Add((id, r)); // los desconectados no tienen rectángulo
        }
        return list;
    }

    public static void RememberWallpapers(Settings s)
    {
        if (s.OriginalWallpapers is not null) return;
        var w = Wallpaper(); var map = new Dictionary<string, string>(); int n = 0;
        foreach (var (id, _) in Monitors())
        {
            var path = w.GetWallpaper(id);
            if (!File.Exists(path)) continue;
            // Windows reutiliza su TranscodedWallpaper y lo pisaría: solo en ese caso hace falta una copia propia.
            if (!path.Contains(@"\Microsoft\Windows\Themes\", StringComparison.OrdinalIgnoreCase)) { map[id] = path; continue; }
            var copy = Path.Combine(AppPaths.Data, "original", $"fondo-{n++}{(Path.HasExtension(path) ? Path.GetExtension(path) : ".jpg")}");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(path, copy, true);
            map[id] = copy;
        }
        s.OriginalWallpapers = map;
    }

    public static void RestoreWallpapers(Settings s)
    {
        if (s.OriginalWallpapers is not { } map) return;
        var w = Wallpaper();
        foreach (var (id, path) in map) if (File.Exists(path)) try { w.SetWallpaper(id, path); } catch (COMException ex) { Log.Error("Restaurar fondo", ex); }
        s.OriginalWallpapers = null;
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static void SetStartup(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue("NOVA Desktop", $"\"{Environment.ProcessPath}\" --background"); else key.DeleteValue("NOVA Desktop", false);
    }
}
