using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Nova.App.Shell;

/// <param name="Launch">Ruta con la que se puede volver a abrir (exe o shell:AppsFolder\…).</param>
public sealed record RunningApp(string Launch, string Exe, string? AppId, string Name, List<nint> Windows);

[StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmt; public int pid; }
[StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public nint p; public nint p2; }
[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore { uint GetCount(); void GetAt(uint i, out PROPERTYKEY k); void GetValue(in PROPERTYKEY k, out PROPVARIANT v); }

static class WindowTracker
{
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(nint h, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore s);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);
    [DllImport("user32.dll")] static extern nint GetWindow(nint h, uint cmd);

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    public static List<RunningApp> Snapshot()
    {
        var apps = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
        Native.EnumWindows((h, _) =>
        {
            if (!IsAppWindow(h) || Identify(h) is not { } a) return true;
            if (!apps.TryGetValue(a.Launch, out var app)) apps[a.Launch] = app = new(a.Launch, a.Exe, a.Id, Modules.Find(a.Launch)?.Name ?? NameOf(a.Launch), []);
            app.Windows.Add(h);
            return true;
        }, 0);
        return [.. apps.Values];
    }

    /// <summary>De qué aplicación es una ventana y con qué se vuelve a abrir.</summary>
    public static (string Launch, string Exe, string? Id)? Identify(nint h)
    {
        Native.GetWindowThreadProcessId(h, out var pid);
        if (Native.ProcessPath(pid) is not { } exe) return null;
        // Las de NOVA también van al dock: sin barra de Windows, una minimizada no tendría otra forma de volver.
        if (pid == Environment.ProcessId) return Ui.NovaWindow.Opened.TryGetValue(h, out var own) ? (own, exe, null) : null;
        // Las apps de la Tienda comparten ApplicationFrameHost: solo las distingue su identificador.
        bool store = Path.GetFileName(exe).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
        var id = AppId(h);
        if (store && id is null) return null;
        // Las empaquetadas con su propio exe solo se pueden volver a abrir por su identificador.
        if (!store && exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) && PackagedId(pid) is { } packaged) { store = true; id = packaged; }
        return (store ? @"shell:AppsFolder\" + id : exe, exe, id);
    }

    /// <summary>Las ventanas de aplicaciones, de la que está más arriba a la de más abajo.</summary>
    public static List<nint> InOrder() { var list = new List<nint>(); Native.EnumWindows((h, _) => { if (IsAppWindow(h)) list.Add(h); return true; }, 0); return list; }

    public static bool IsAppWindow(nint h)
    {
        if (!Native.IsWindowVisible(h) || Native.GetWindowTextLength(h) == 0) return false;
        long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
        if ((ex & Native.WS_EX_TOOLWINDOW) != 0 || GetWindow(h, 4) != 0 && (ex & Native.WS_EX_APPWINDOW) == 0) return false;
#if DEBUG
        // Para probar sin mover las ventanas del usuario.
        if (Environment.GetEnvironmentVariable("NOVA_ONLY_WINDOWS") is { } only && !Native.Title(h).Contains(only)) return false;
#endif
        // «Cloaked»: ventana suspendida o de otro escritorio virtual.
        return Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) != 0 || cloaked == 0;
    }

    /// <summary>Ventana que de verdad tapa lo que tiene debajo; las capas de juegos y grabadoras ocupan toda la pantalla, pero son transparentes.</summary>
    public static bool Hides(nint h) => IsAppWindow(h) && !Native.IsIconic(h) && (Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) & (0x20 | Native.WS_EX_NOACTIVATE)) == 0;

    public static string? Text(IPropertyStore store, Guid format, int id)
    {
        store.GetValue(new PROPERTYKEY { fmt = format, pid = id }, out var v);
        var s = v.vt == 31 ? Marshal.PtrToStringUni(v.p) : null;
        PropVariantClear(ref v);
        return s;
    }

    static string? AppId(nint h)
    {
        if (SHGetPropertyStoreForWindow(h, typeof(IPropertyStore).GUID, out var store) != 0) return null;
        try { return Text(store, new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5); }
        finally { Marshal.ReleaseComObject(store); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(nint process, ref int length, System.Text.StringBuilder id);
    /// <summary>Con qué abrirla y de dónde sacar nombre e icono: las empaquetadas solo responden por su identificador.</summary>
    public static string LaunchOf(uint pid, string exe) => exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) && PackagedId(pid) is { } id ? @"shell:AppsFolder\" + id : exe;
    static string? PackagedId(uint pid)
    {
        var p = Native.OpenProcess(0x1000, false, pid);
        if (p == 0) return null;
        try { int n = 256; var s = new System.Text.StringBuilder(n); return GetApplicationUserModelId(p, ref n, s) == 0 ? s.ToString() : null; }
        finally { Native.CloseHandle(p); }
    }

    public static string NameOf(string exe)
    {
        if (Names.TryGetValue(exe, out var n)) return n;
        if (exe.StartsWith("shell:")) n = ShellOps.DisplayName(exe); else try { n = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch (IOException) { }
        return Names[exe] = string.IsNullOrWhiteSpace(n) ? Path.GetFileNameWithoutExtension(exe) : n;
    }

    /// <param name="front">La ventana en uso.</param>
    public static void Activate(RunningApp app, nint front)
    {
        int at = app.Windows.IndexOf(front);
        if (at >= 0 && app.Windows.Count == 1 && !Native.IsIconic(front)) { Resize(front, 6, 0xF020); return; } // otro clic minimiza, como la barra de tareas
        Focus(app.Windows[(at + 1) % app.Windows.Count]);
    }

    public static void Focus(nint h)
    {
        if (Native.IsIconic(h)) Resize(h, 9, 0xF120);
        WinKey.BringToFront(h); // con Windows+1…9 NOVA no ha recibido ningún clic y Windows no le dejaría
    }

    /// <summary>Windows no deja tocar así las ventanas de un programa abierto como administrador (el Administrador de tareas, por ejemplo), pero sí pedirles lo mismo que su botón.</summary>
    static void Resize(nint h, int show, int command)
    {
        bool was = Native.IsIconic(h); Native.ShowWindow(h, show);
        if (Native.IsIconic(h) == was) Native.PostMessage(h, 0x112, command, 0); // WM_SYSCOMMAND
    }

    /// <summary>Con Win+D el escritorio sube por encima de las ventanas; al pulsar el fondo también queda activo, pero sigue debajo de ellas.</summary>
    /// <returns>true también si no hay ninguna ventana abierta que tapar.</returns>
    public static bool DesktopRaised(nint desktop)
    {
        for (nint h = desktop; (h = GetWindow(h, 2)) != 0;) if (IsAppWindow(h)) return true;
        for (nint h = desktop; (h = GetWindow(h, 3)) != 0;) if (IsAppWindow(h) && !Native.IsIconic(h)) return false;
        return true;
    }

    /// <summary>Un juego o vídeo a pantalla completa en ese monitor.</summary>
    public static bool IsFullscreen(nint h, System.Drawing.Rectangle monitor)
    {
        if (h == 0 || IsDesktop(h) || !Solid(h) || !Native.GetWindowRect(h, out var r)) return false;
        return FillsScreen(System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), monitor, IsZoomed(h), (Native.GetWindowLongPtr(h, -16) & 0xC40000) == 0xC40000 && Native.ClassName(h) != "ApplicationFrameWindow");
    }
    /// <param name="framed">Conserva título y bordes para cambiarla de tamaño: ocupa todo porque la barra está oculta, pero no está a pantalla completa. Los programas los quitan al pasar a ella.</param>
    internal static bool FillsScreen(System.Drawing.Rectangle window, System.Drawing.Rectangle monitor, bool zoomed, bool framed) => !zoomed && window.Contains(monitor) && (!framed || window.Top < monitor.Top);

    /// <summary>Se ve de verdad. La ventana activa puede ser invisible, estar suspendida o ser la capa transparente de una grabadora.</summary>
    static bool Solid(nint h) => Native.IsWindowVisible(h) && !Native.IsIconic(h) && (Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) & (0x20 | Native.WS_EX_NOACTIVATE)) == 0 && (Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) != 0 || cloaked == 0);

    /// <summary>La ventana que manda en un monitor: la activa si está en él o, si no, la que esté más arriba.</summary>
    /// <returns>0 si no hay ninguna.</returns>
    public static nint TopOn(System.Drawing.Rectangle monitor, nint front)
    {
        bool Here(nint h) => Native.GetWindowRect(h, out var r) && monitor.Contains(r.Left + r.Width / 2, r.Top + r.Height / 2);
        if (front != 0 && !IsDesktop(front) && Solid(front) && Here(front)) return front;
        nint found = 0; Native.EnumWindows((h, _) => { if (!IsAppWindow(h) || !Solid(h) || !Here(h)) return true; found = h; return false; }, 0); return found;
    }
    [DllImport("user32.dll")] public static extern bool IsZoomed(nint h);
    public static bool IsDesktop(nint h) => Native.ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
}
