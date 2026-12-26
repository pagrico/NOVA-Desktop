using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Nova.Core;

namespace Nova.App.Shell;

/// <summary>
/// Retira la barra de Windows mientras NOVA la sustituye. No cierra ni modifica el Explorador: solo oculta sus ventanas.
/// Un proceso vigilante la devuelve si NOVA termina por lo que sea, incluido un fallo.
/// </summary>
static class Taskbar
{
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint h, int cmd);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);

    static nint hook, hidden; static bool peeking; static Process? guard;
    static readonly Native.WinEventProc Shown = (_, _, h, obj, _, _, _) => { if (obj == 0 && !peeking && IsBar(h)) ShowWindowAsync(h, 0); };
    static bool IsBar(nint h) => Native.ClassName(h) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    static IEnumerable<nint> Bars()
    {
        foreach (var name in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (nint h = 0; (h = Native.FindWindowEx(0, h, name, null)) != 0;) yield return h;
    }

    public static bool Replaced => hook != 0;

    /// <param name="originalAutoHide">Cómo la tenía el usuario; es lo que restaurará el vigilante.</param>
    public static void Hide(bool originalAutoHide)
    {
        if (guard is null or { HasExited: true })
            try { guard = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--guard", Environment.ProcessId.ToString(), originalAutoHide ? "1" : "0"]) { UseShellExecute = false, CreateNoWindow = true }); }
            catch (System.ComponentModel.Win32Exception ex) { Log.Error("Sin vigilante no se oculta la barra", ex); return; }
        var bar = Native.FindWindow("Shell_TrayWnd", null); if (bar == 0 || peeking) return;
        if (Replaced && bar == hidden) { foreach (var h in Bars().Where(Native.IsWindowVisible)) ShowWindowAsync(h, 0); return; }
        Unhook(); hidden = bar;
        Native.GetWindowThreadProcessId(bar, out var explorer);
        // Windows vuelve a mostrarla con algunos avisos; se oculta otra vez en cuanto lo hace.
        hook = Native.SetWinEventHook(0x8002, 0x8002, 0, Shown, explorer, 0, 0);
        foreach (var h in Bars()) ShowWindowAsync(h, 0);
    }

    static void Unhook() { if (hook != 0) UnhookWinEvent(hook); hook = 0; }
    public static void Show() { Unhook(); foreach (var h in Bars()) ShowWindowAsync(h, 8); }

    /// <summary>La enseña un rato, para usar el menú propio de algún icono de segundo plano.</summary>
    public static void Peek()
    {
        if (!Replaced) return;
        peeking = true; foreach (var h in Bars()) ShowWindowAsync(h, 8);
        Native.SetForegroundWindow(Native.FindWindow("Shell_TrayWnd", null));
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        t.Tick += (_, _) => { t.Stop(); peeking = false; if (Replaced) foreach (var h in Bars()) ShowWindowAsync(h, 0); };
        t.Start();
    }

    /// <summary>Los fallos salen con un código muy negativo; cerrarla, actualizarla (0) o finalizarla desde otro programa (1 o -1), no. 0xC000013A es el cierre de sesión.</summary>
    internal static bool Crashed(int code) => code < -1 && code != unchecked((int)0xC000013A);

    /// <summary>Cuerpo del vigilante: espera a que NOVA termine y deja la barra como estaba. Si ha sido un fallo, la vuelve a abrir.</summary>
    public static void Guard(int pid, bool autoHide)
    {
        var since = Stopwatch.StartNew(); int code = 0;
        try { using var p = Process.GetProcessById(pid); _ = p.SafeHandle; p.WaitForExit(); code = p.ExitCode; } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        Toasts.Restore();
        if (!Bars().All(Native.IsWindowVisible)) { DesktopShell.TaskbarAutoHide = autoHide; foreach (var h in Bars()) Native.ShowWindow(h, 8); }
        if (!Crashed(code)) return;
        Log.Info($"NOVA se cerró por un fallo (0x{code:X8})");
        if (since.Elapsed > TimeSpan.FromMinutes(1)) Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--background") { UseShellExecute = false })?.Dispose(); // si falla nada más abrirse, no se insiste
    }
}
