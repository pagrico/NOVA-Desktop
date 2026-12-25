using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Nova.App.Files;
using Nova.Core;

namespace Nova.App.Connect;

/// <param name="Path">Su carpeta; null si está instalada pero cerrada o sin cuenta.</param>
sealed record Cloud(string Name, string? Path, string? Exe);

/// <summary>Recoge lo que el móvil deja en la nube del usuario. NOVA no habla con ninguna nube: solo mira la carpeta que su aplicación sincroniza.</summary>
static class PhoneInbox
{
    static ConnectSettings S => App.Settings.Connect;
    static readonly Dictionary<string, (long, DateTime)> Seen = new(StringComparer.OrdinalIgnoreCase); static readonly Dictionary<string, DateTime> Retry = new(StringComparer.OrdinalIgnoreCase); static DispatcherTimer? timer; static string watched = "";
    public static string To => S.InboxTo.Length > 0 ? S.InboxTo : Path.Combine(KnownFolders.Downloads, "Del móvil");
    public static (string Name, DateTime When)? Last { get; private set; }
    public static string? Problem { get; private set; }
    public static bool Busy { get; private set; }
    public static event Action? Changed;

    /// <summary>shortcut: mira cada 15 s en vez de esperar un aviso, porque las unidades virtuales de las nubes no siempre avisan; si algún día avisan todas, usar FileSystemWatcher.</summary>
    public static void Start() { Sync(); App.SettingsChanged += Sync; }
    static void Sync()
    {
        if (S.Inbox != watched) { watched = S.Inbox; Seen.Clear(); Retry.Clear(); Problem = null; } if (S.Inbox.Length == 0) { timer?.Stop(); return; }
        if (timer is null) { timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) }; timer.Tick += (_, _) => _ = LookAsync(); } if (!timer.IsEnabled) timer.Start();
    }

    /// <summary>Se llama desde la interfaz; el trabajo va aparte, porque leer de la nube puede tardar minutos.</summary>
    public static async Task LookAsync()
    {
        if (Busy || S.Inbox.Length == 0) return; Busy = true; string from = S.Inbox, to = To; var taken = new List<string>(); string? problem = null;
        try
        {
            var ready = await Task.Run(() => Directory.Exists(from) ? Inbox.Ready(from, Seen) : []); if (ready.Count > 0) Changed?.Invoke();
            foreach (var f in ready)
            {
                if (S.Inbox != from) break; if (Retry.TryGetValue(f, out var at) && at > DateTime.Now) { problem = Problem; continue; }
                try { taken.Add(await Task.Run(() => Inbox.Take(f, to))); Retry.Remove(f); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Recibir del móvil", ex); problem = $"No se ha podido recoger «{Path.GetFileName(f)}»: {Why(ex)}"; if (!Retry.ContainsKey(f)) App.Notify("No se ha podido recoger un archivo del móvil", Path.GetFileName(f) + " sigue en tu nube. NOVA volverá a probar."); Retry[f] = DateTime.Now.AddMinutes(5); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("Buzón del móvil: " + ex.Message); problem = ex.Message; } // la nube se ha cerrado mientras se miraba
        finally { Busy = false; }
        bool changed = taken.Count > 0 || problem != Problem; Problem = problem; if (taken.Count > 0) { Last = (Path.GetFileName(taken[^1]), DateTime.Now); App.Notify("Ha llegado del móvil", taken.Count == 1 ? Path.GetFileName(taken[0]) : $"{taken.Count} archivos", () => App.OpenFiles(to)); } if (changed) Changed?.Invoke();
    }

    static string Why(Exception ex) => (ex.HResult & 0xFFFF) switch { 32 or 33 => "lo está usando otro programa.", 39 or 112 => "no queda espacio en el disco.", 5 => "Windows no deja leerlo o quitarlo.", _ => ex.Message };

    /// <summary>Dos miradas seguidas: la primera solo comprueba que nada esté a medio subir.</summary>
    public static async Task LookNowAsync() { Retry.Clear(); await LookAsync(); await Task.Delay(1500); await LookAsync(); }

    /// <summary>Las nubes instaladas en este equipo.</summary>
    public static List<Cloud> Clouds()
    {
        string Of(Environment.SpecialFolder f) => Environment.GetFolderPath(f); string home = Of(Environment.SpecialFolder.UserProfile), local = Of(Environment.SpecialFolder.LocalApplicationData), programs = Of(Environment.SpecialFolder.ProgramFiles); var l = new List<Cloud>();
        void Add(string name, string? path, params string[] exes) { var exe = exes.FirstOrDefault(File.Exists); if (path is not null || exe is not null) l.Add(new(name, path, exe)); }
        string? google = null; foreach (var root in DriveInfo.GetDrives().Where(d => { try { return d.IsReady && d.VolumeLabel == "Google Drive"; } catch (IOException) { return false; } }).Select(d => d.Name).Append(home)) google ??= new[] { "Mi unidad", "My Drive" }.Select(n => Path.Combine(root, n)).FirstOrDefault(Directory.Exists);
        var drive = Path.Combine(programs, "Google", "Drive File Stream"); Add("Google Drive", google, Directory.Exists(drive) ? [.. Directory.EnumerateDirectories(drive).Select(d => Path.Combine(d, "GoogleDriveFS.exe")).OrderByDescending(File.GetLastWriteTimeUtc)] : []);
        // La carpeta de OneDrive sigue ahí aunque se desinstale: sin el programa no se sincroniza nada.
        string[] one = [Path.Combine(local, "Microsoft", "OneDrive", "OneDrive.exe"), Path.Combine(programs, "Microsoft OneDrive", "OneDrive.exe")]; if (one.Any(File.Exists)) Add("OneDrive", Environment.GetEnvironmentVariable("OneDrive") is { } o && Directory.Exists(o) ? o : null, one);
        if (Dropbox(local) is { } box) Add("Dropbox", box); var apple = Path.Combine(home, "iCloudDrive"); if (Directory.Exists(apple)) Add("iCloud", apple); return l;
    }
    static string? Dropbox(string local)
    {
        try { using var j = JsonDocument.Parse(File.ReadAllText(Path.Combine(local, "Dropbox", "info.json"))); return j.RootElement.TryGetProperty("personal", out var p) && p.GetProperty("path").GetString() is { } path && Directory.Exists(path) ? path : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException) { return null; }
    }
}
