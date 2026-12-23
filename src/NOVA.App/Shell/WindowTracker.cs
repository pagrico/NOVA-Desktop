using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Nova.App.Shell;

/// <param name="Launch">Ruta con la que se puede volver a abrir (exe o shell:AppsFolder\…).</param>
public sealed record RunningApp(string Launch, string Exe, string? AppId, string Name, List<nint> Windows);

static class WindowTracker
{
    [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmt; public int pid; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public nint p; public nint p2; }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { uint GetCount(); void GetAt(uint i, out PROPERTYKEY k); void GetValue(in PROPERTYKEY k, out PROPVARIANT v); }
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(nint h, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore s);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);
    [DllImport("user32.dll")] static extern nint GetWindow(nint h, uint cmd);

    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    public static List<RunningApp> Snapshot()
    {
        var apps = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
        uint me = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            if (!IsAppWindow(h)) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == me || Native.ProcessPath(pid) is not { } exe) return true;
            // Las apps de la Tienda comparten ApplicationFrameHost: solo las distingue su identificador.
            bool store = Path.GetFileName(exe).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
            var id = AppId(h);
            if (store && id is null) return true;
            var launch = store ? @"shell:AppsFolder\" + id : exe;
            if (!apps.TryGetValue(launch, out var app)) apps[launch] = app = new(launch, exe, id, store ? WindowTitle(h) : NameOf(exe), []);
            app.Windows.Add(h);
            return true;
        }, 0);
        return [.. apps.Values];
    }

    static bool IsAppWindow(nint h)
    {
        if (!Native.IsWindowVisible(h) || Native.GetWindowTextLength(h) == 0) return false;
        long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
        if ((ex & Native.WS_EX_TOOLWINDOW) != 0 || GetWindow(h, 4) != 0 && (ex & Native.WS_EX_APPWINDOW) == 0) return false;
        // «Cloaked»: ventana suspendida o de otro escritorio virtual.
        return Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) != 0 || cloaked == 0;
    }

    static string? AppId(nint h)
    {
        if (SHGetPropertyStoreForWindow(h, typeof(IPropertyStore).GUID, out var store) != 0) return null;
        try
        {
            store.GetValue(new PROPERTYKEY { fmt = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 }, out var v);
            var s = v.vt == 31 ? Marshal.PtrToStringUni(v.p) : null;
            PropVariantClear(ref v);
            return s;
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    static string WindowTitle(nint h) { var s = new System.Text.StringBuilder(256); GetWindowText(h, s, 256); return s.ToString(); }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint h, System.Text.StringBuilder s, int n);

    static string NameOf(string exe)
    {
        if (Names.TryGetValue(exe, out var n)) return n;
        try { n = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch (IOException) { }
        return Names[exe] = string.IsNullOrWhiteSpace(n) ? Path.GetFileNameWithoutExtension(exe) : n;
    }

    public static void Activate(RunningApp app)
    {
        var front = Native.GetForegroundWindow();
        int at = app.Windows.IndexOf(front);
        if (at >= 0 && app.Windows.Count == 1) { Native.ShowWindow(front, 6); return; } // otro clic minimiza, como la barra de tareas
        var h = app.Windows[(at + 1) % app.Windows.Count];
        if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
        Native.SetForegroundWindow(h);
    }

    /// <summary>Un juego o vídeo a pantalla completa en ese monitor.</summary>
    public static bool IsFullscreen(nint h, System.Drawing.Rectangle monitor)
    {
        if (h == 0 || IsDesktop(h) || !Native.GetWindowRect(h, out var r)) return false;
        return r.Left <= monitor.Left && r.Top <= monitor.Top && r.Right >= monitor.Right && r.Bottom >= monitor.Bottom && !Zoomed(h);
    }
    [DllImport("user32.dll")] static extern bool IsZoomed(nint h);
    static bool Zoomed(nint h) => IsZoomed(h);
    public static bool IsDesktop(nint h) => Native.ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
}
