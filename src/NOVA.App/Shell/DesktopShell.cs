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

    /// <summary>Al iniciar sesión el Explorador tarda un poco en crear la barra y el fondo; antes no hay nada que ocultar ni donde colocarse.</summary>
    public static bool Ready => Native.FindWindow("Shell_TrayWnd", null) != 0 && IconHost() != 0;

    // ---------- Arranque con Windows ----------

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    static readonly string startup = "NOVA Desktop" + (Environment.GetEnvironmentVariable("NOVA_DATA") is null ? "" : " (prueba)"); // las pruebas no tocan el arranque de verdad

    /// <summary>Con una tarea de inicio de sesión: la clave Run abre los programas en fila y con retraso (medido: 32 s con veinte). No pide administrador.</summary>
    public static void SetStartup(bool on)
    {
        bool task = false;
        try
        {
            dynamic folder = Tasks();
            if (on) { using var me = System.Security.Principal.WindowsIdentity.GetCurrent(); folder.RegisterTask(startup, StartupTask(Environment.ProcessPath!, me.User!.Value), 6, null, null, 3, null); task = true; }
            else if (HasTask(folder)) folder.DeleteTask(startup, 0);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException) { Log.Error("Tarea de inicio", ex); }
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on && !task) key.SetValue(startup, $"\"{Environment.ProcessPath}\" --background"); else key.DeleteValue(startup, false);
    }

    /// <summary>Pasa a la tarea a quien venía arrancando con la clave Run, salvo que la haya desactivado en el Administrador de tareas.</summary>
    public static void UpgradeStartup()
    {
        try
        {
            if (HasTask(Tasks())) return;
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey); if (approved?.GetValue(startup) is byte[] { Length: > 0 } state && (state[0] & 1) != 0) return;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException) { Log.Error("Tarea de inicio", ex); return; }
        SetStartup(true); Log.Info("NOVA arranca ahora con una tarea de inicio de sesión");
    }

    static dynamic Tasks() { dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!; service.Connect(); return service.GetFolder("\\"); }
    static bool HasTask(dynamic folder) { foreach (dynamic t in folder.GetTasks(0)) if (t.Name == startup) return true; return false; }

    /// <summary>Sin retraso, sin límite de tiempo, también con batería, y con prioridad 2 (por encima de lo normal), que NOVA devuelve en cuanto ha arrancado.</summary>
    internal static string StartupTask(string exe, string user)
    {
        user = System.Security.SecurityElement.Escape(user);
        return $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Abre NOVA Desktop al iniciar sesión. Se quita en Ajustes → Escritorio.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>2</Priority></Settings>
              <Actions Context="Author"><Exec><Command>{System.Security.SecurityElement.Escape(exe)}</Command><Arguments>--background</Arguments></Exec></Actions>
            </Task>
            """;
    }
}
