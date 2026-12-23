using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Shell;

public sealed record BackgroundApp(string Name, string Launch, string Exe, long Memory);

/// <summary>Finalizar aplicaciones y ver las que siguen en segundo plano.</summary>
static class Tasks
{
    static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    static List<Process> Running(string exe)
    {
        var list = new List<Process>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            if (string.Equals(Native.ProcessPath((uint)p.Id), exe, StringComparison.OrdinalIgnoreCase)) list.Add(p); else p.Dispose();
        return list;
    }

    /// <summary>Termina la aplicación con todos sus procesos, sin preguntar: así lo quiere el usuario.</summary>
    public static void End(RunningApp app)
    {
        // Terminar el Explorador apagaría el escritorio entero: solo se cierran sus ventanas.
        if (IsShell(app.Exe)) { foreach (var h in app.Windows) Native.PostMessage(h, 0x10, 0, 0); return; }
        var exe = app.Exe;
        if (Path.GetFileName(exe).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            // Las apps de la Tienda comparten marco; la aplicación real es la ventana de dentro.
            var core = app.Windows.Select(h => Native.FindWindowEx(h, 0, "Windows.UI.Core.CoreWindow", null)).FirstOrDefault(h => h != 0);
            Native.GetWindowThreadProcessId(core, out var pid);
            if (core == 0 || Native.ProcessPath(pid) is not { } inner) { foreach (var h in app.Windows) Native.PostMessage(h, 0x10, 0, 0); return; }
            exe = inner;
        }
        End(app.Name, exe);
    }

    public static bool End(string name, string exe)
    {
        if (IsShell(exe) || string.Equals(exe, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return false;
        try { foreach (var p in Running(exe)) using (p) if (!p.HasExited) p.Kill(); Log.Info($"Finalizada {Path.GetFileName(exe)}"); return true; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { Log.Error("Finalizar tarea", ex); Dialogs.Error(null, "No se pudo finalizar", $"{name} se ejecuta con más permisos que NOVA. Puedes finalizarla desde el Administrador de tareas."); return false; }
    }

    static bool IsShell(string exe) => exe.Equals(Path.Combine(Windows, "explorer.exe"), StringComparison.OrdinalIgnoreCase);

    /// <summary>Aplicaciones en marcha que tienen icono junto al reloj, según la lista que guarda Windows.</summary>
    public static List<BackgroundApp> Background()
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        var list = new List<BackgroundApp>(); if (root is null) return list;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = Process.GetProcesses(); var byName = all.ToLookup(p => p.ProcessName, StringComparer.OrdinalIgnoreCase); // una sola lectura: pedirla por cada icono tarda diez veces más
        foreach (var id in root.GetSubKeyNames())
        {
            using var key = root.OpenSubKey(id);
            if (key?.GetValue("ExecutablePath") is not string raw || Resolve(raw) is not { } exe || !seen.Add(exe) || exe.StartsWith(Windows, StringComparison.OrdinalIgnoreCase) || exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) continue;
            long memory = 0; string? launch = null;
            foreach (var p in byName[Path.GetFileNameWithoutExtension(exe)].Where(p => string.Equals(Native.ProcessPath((uint)p.Id), exe, StringComparison.OrdinalIgnoreCase))) { launch ??= WindowTracker.LaunchOf((uint)p.Id, exe); try { memory += p.WorkingSet64; } catch (InvalidOperationException) { } }
            if (launch is not null) list.Add(new(WindowTracker.NameOf(launch), launch, exe, memory));
        }
        foreach (var p in all) p.Dispose();
        return [.. list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    /// <summary>Windows guarda algunas rutas como «{identificador de carpeta}\resto».</summary>
    internal static string? Resolve(string path)
    {
        if (!path.StartsWith('{')) return path;
        int end = path.IndexOf('}');
        return end > 0 && Guid.TryParse(path[..(end + 1)], out var id) && SHGetKnownFolderPath(id, 0, 0, out var folder) == 0 ? folder + path[(end + 1)..] : null;
    }
}
