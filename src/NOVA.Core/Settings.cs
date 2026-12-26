using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nova.Core;

public enum DockEdge { Bottom, Top, Left, Right }
public enum DockHide { Never, Smart, Always }
public enum FileView { Details, Compact, Icons, Gallery }
public enum AppOrder { Manual, Name, MostUsed }
public enum WallpaperMode { None, Generated, Image, Folder, Video }

public sealed class DockItem
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Separator { get; set; }
}

public sealed class DockSettings
{
    public bool Enabled { get; set; } = true;
    public DockEdge Edge { get; set; } = DockEdge.Bottom;
    public double IconSize { get; set; } = 48;
    public double Magnify { get; set; } = 1.35;
    public double Opacity { get; set; } = 0.72;
    public double Margin { get; set; } = 10;
    public DockHide Hide { get; set; } = DockHide.Smart;
    public bool ShowRunning { get; set; } = true;
    public bool ShowLabels { get; set; } = true;
    /// <summary>Botón del menú de NOVA al principio, y reloj con el centro de control al final.</summary>
    public bool ShowMenu { get; set; } = true;
    public bool ShowStatus { get; set; } = true;
    public bool ShowPreviews { get; set; } = true;
    /// <summary>Un dock en cada monitor, como la barra de Windows.</summary>
    public bool AllScreens { get; set; } = true;
    /// <summary>Identificador del monitor cuando solo se quiere en uno; vacío: el principal.</summary>
    public string Screen { get; set; } = "";
    /// <summary>Solo para convertir ajustes anteriores a la 1.0.19, que guardaban el número de orden: Windows lo cambia al conectar y desconectar pantallas.</summary>
    public int Monitor { get; set; }
    public List<DockItem> Items { get; set; } = [];
}

public sealed class WidgetSettings
{
    public string Type { get; set; } = "";
    public bool Enabled { get; set; }
    /// <summary>Como en <see cref="DockSettings"/>.</summary>
    public string Screen { get; set; } = "";
    public int Monitor { get; set; }
    /// <summary>Casillas de <see cref="WidgetGrid"/>. Cols 0: aún sin colocar.</summary>
    public int Col { get; set; }
    public int Row { get; set; }
    public int Cols { get; set; }
    public int Rows { get; set; }
    /// <summary>Lo que abre una tarjeta: web, aplicación, archivo o carpeta.</summary>
    public string Url { get; set; } = "";
    /// <summary>Nombre del grupo que muestra, o el de la tarjeta.</summary>
    public string Group { get; set; } = "";
    /// <summary>Aplicaciones por fila; 0: las que quepan.</summary>
    public int PerRow { get; set; }
    public double IconSize { get; set; } = 38;
    /// <summary>Píxeles entre una fila de aplicaciones y la siguiente.</summary>
    public double RowGap { get; set; } = 14;
    /// <summary>Píxeles entre columnas; 0: repartidas por el ancho.</summary>
    public double ColumnGap { get; set; }
    public double NameSize { get; set; } = 11;
    public bool HideNames { get; set; }
    public bool HideTitle { get; set; }
    /// <summary>Sin la lupa para buscar dentro del grupo.</summary>
    public bool HideSearch { get; set; }
    /// <summary>Modos de pantalla que no se enseñan, por identificador.</summary>
    public List<string> Hidden { get; set; } = [];
    public AppOrder Order { get; set; }
    /// <summary>Variante de aspecto; hoy solo la usa el reloj.</summary>
    public string Style { get; set; } = "";
    public bool Seconds { get; set; }
    /// <summary>Sin fondo ni borde: el contenido va directamente sobre el escritorio.</summary>
    public bool Plain { get; set; }
    /// <summary>Solo cuentan sin fondo.</summary>
    public TextInk Ink { get; set; }
    public TextGlow Glow { get; set; }
    /// <summary>Solo para convertir ajustes anteriores a la 1.1, que guardaban coordenadas sueltas.</summary>
    public double X { get; set; } = double.NaN;
    public double Y { get; set; } = double.NaN;
    public double Scale { get; set; } = 1;
}

public class WallpaperChoice
{
    public WallpaperMode Mode { get; set; }
    public string Path { get; set; } = "";
    public string Style { get; set; } = "Aurora";
}

/// <summary>El fondo del monitor principal, o de todos si no hay uno distinto en cada uno.</summary>
public sealed class WallpaperSettings : WallpaperChoice
{
    /// <summary>Los de los demás monitores, por su identificador; el que no está usa el general.</summary>
    public Dictionary<string, WallpaperChoice> Monitors { get; set; } = [];
    public WallpaperChoice For(string monitor) => DifferentPerMonitor && Monitors.TryGetValue(monitor, out var own) ? own : this;

    /// <summary>El fondo que hay que cambiar para que cambie solo ese monitor.</summary>
    public WallpaperChoice Edit(string monitor, string main, IEnumerable<string> all)
    {
        WallpaperChoice Copy() => new() { Mode = Mode, Path = Path, Style = Style };
        if (!DifferentPerMonitor) return this;
        if (monitor != main) { if (!Monitors.ContainsKey(monitor)) Monitors[monitor] = Copy(); return Monitors[monitor]; }
        foreach (var other in all) if (other != main) Monitors.TryAdd(other, Copy()); // los que usaban el general se quedan como están
        Monitors.Remove(main); return this;
    }
    public void Clear() { Mode = WallpaperMode.None; Monitors.Clear(); }

    public int RotateMinutes { get; set; }
    public bool DifferentPerMonitor { get; set; }
    /// <summary>Solo con un vídeo o un GIF.</summary>
    public bool PauseWhenCovered { get; set; } = true;
    public bool PauseOnBattery { get; set; } = true;
}

/// <summary>Todo lo que cambia al pasar de un espacio de trabajo a otro.</summary>
public sealed class Look
{
    public string Theme { get; set; } = "Minimal Dark";
    public string Accent { get; set; } = "#7C8CFF";
    /// <summary>Color de fondo del tema Custom.</summary>
    public string CustomBackground { get; set; } = "#14161C";
    public double CornerRadius { get; set; } = 14;
    public double WidgetOpacity { get; set; } = 0.6;
    public bool HideDesktopIcons { get; set; }
    public bool AutoHideTaskbar { get; set; }
    public DockSettings Dock { get; set; } = new();
    public List<WidgetSettings> Widgets { get; set; } = [];
    /// <summary>Casillas con las que se hizo el diseño de cada monitor. Se mantienen aunque cambie la resolución o la escala.</summary>
    public Dictionary<string, GridSize> Grids { get; set; } = [];
    public WallpaperSettings Wallpaper { get; set; } = new();
}

public sealed class Workspace
{
    public string Name { get; set; } = "";
    /// <summary>Procesos (sin .exe) que activan este espacio al abrirse.</summary>
    public List<string> TriggerApps { get; set; } = [];
    /// <summary>Perfil de ventanas que se coloca al activarlo; vacío: ninguno.</summary>
    public string Windows { get; set; } = "";
    public Look Look { get; set; } = new();
}

public sealed class OrganizeRule
{
    public string Extensions { get; set; } = "";
    public string Destination { get; set; } = "";
}

public sealed class TodoItem
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

public enum SortKey { Name, Date, Kind, Size, Packed, Ratio, Folder }
/// <summary>Cómo se dejó una carpeta: vista y orden.</summary>
public sealed class FolderLook { public string Path { get; set; } = ""; public FileView View { get; set; } public SortKey Sort { get; set; } public bool Descending { get; set; } }

public sealed class FilesSettings
{
    /// <summary>Cada carpeta conserva su vista y su orden.</summary>
    public bool RememberLooks { get; set; } = true;
    /// <summary>La última que se ha cambiado, al final. Solo las 300 más recientes.</summary>
    public List<FolderLook> Looks { get; set; } = [];
    public FolderLook? LookOf(string path) => RememberLooks ? Looks.FirstOrDefault(l => l.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) : null;
    public void Remember(FolderLook look) { if (!RememberLooks) return; Looks.RemoveAll(l => l.Path.Equals(look.Path, StringComparison.OrdinalIgnoreCase)); Looks.Add(look); if (Looks.Count > 300) Looks.RemoveRange(0, Looks.Count - 300); }
    /// <summary>Calcula lo que ocupa cada carpeta en la vista de detalles. Lee el disco: por eso se elige.</summary>
    public bool FolderSizes { get; set; }
    public bool ShowHidden { get; set; }
    public bool ShowExtensions { get; set; } = true;
    public bool ShowPreview { get; set; } = true;
    public bool RestoreSession { get; set; } = true;
    public bool OpenArchivesAsFolders { get; set; } = true;
    public FileView View { get; set; } = FileView.Details;
    public List<string> Favorites { get; set; } = [];
    public List<string> Recent { get; set; } = [];
    public List<string> Session { get; set; } = [];
    public List<string> Searches { get; set; } = [];
}

public sealed class Settings
{
    public bool FirstRun { get; set; } = true;
    public string ActiveWorkspace { get; set; } = "Personal";
    public string Hotkey { get; set; } = "Alt+Space";
    public string FilesHotkey { get; set; } = "Win+Shift+E";
    /// <summary>Retirar la barra de tareas de Windows: el dock y el menú de NOVA hacen su trabajo.</summary>
    public bool ReplaceTaskbar { get; set; } = true;
    public bool WinKeyMenu { get; set; } = true;
    /// <summary>Selector de espacio de trabajo en el borde superior.</summary>
    public bool ModeBar { get; set; } = true;
    /// <summary>Ya se avisó de que la barra de Windows queda oculta.</summary>
    public bool TaskbarNotice { get; set; }
    /// <summary>Aplicaciones fijadas en el menú; null hasta que se crea la selección inicial.</summary>
    public List<DockItem>? StartPins { get; set; }
    /// <summary>Grupos de aplicaciones del escritorio, iguales en todos los espacios.</summary>
    public Dictionary<string, List<DockItem>> AppGroups { get; set; } = [];
    public bool Animations { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool CheckUpdates { get; set; } = true;
    public bool LockWidgets { get; set; }
    public bool ClipboardHistory { get; set; } = true;
    public bool AutoOrganizeDownloads { get; set; }
    public int MonitorSeconds { get; set; } = 2;
    public string WeatherCity { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<TodoItem> Todos { get; set; } = [];
    public int PomodoroMinutes { get; set; } = 25;
    public FilesSettings Files { get; set; } = new();
    public NoticeSettings Notices { get; set; } = new();
    public WindowSettings Windows { get; set; } = new();
    public SearchSettings Search { get; set; } = new();
    public ClipSettings Clips { get; set; } = new();
    public CaptureSettings Capture { get; set; } = new();
    public Media.MediaSettings Media { get; set; } = new();
    public ConnectSettings Connect { get; set; } = new();
    public Look Look { get; set; } = new();
    public List<Workspace> Workspaces { get; set; } = [];
    public List<OrganizeRule> Rules { get; set; } = [];
    public Dictionary<string, int> Usage { get; set; } = [];
    /// <summary>Fondo de cada monitor antes de que NOVA lo cambiara, para poder restaurarlo.</summary>
    public Dictionary<string, string>? OriginalWallpapers { get; set; }
    public bool? OriginalIconsHidden { get; set; }
    public bool? OriginalTaskbarAutoHide { get; set; }
}

public static class SettingsStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string FilePath => Path.Combine(AppPaths.Data, "settings.json");

    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json), Json)!;

    public static Settings Load(string? path = null) => Read<Settings>(path ?? FilePath);
    public static void Save(Settings settings, string? path = null) => Write(path ?? FilePath, settings);

    /// <summary>Si está dañado se lee la copia anterior, y si tampoco vale se empieza de cero.</summary>
    public static T Read<T>(string path) where T : new()
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                if (JsonSerializer.Deserialize<T>(File.ReadAllText(candidate), Json) is { } s) return s;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Log.Error($"Configuración ilegible: {candidate}", ex);
                try { File.Copy(candidate, candidate + ".corrupt", true); } catch (IOException) { }
            }
        }
        return new T();
    }

    /// <summary>Escritura atómica: un corte de luz deja la versión anterior intacta.</summary>
    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
        else File.Move(tmp, path);
    }
}

public sealed class SearchSettings
{
    /// <summary>Ruta, aplicación o «cmd:nombre» de lo marcado como favorito.</summary>
    public List<string> Favorites { get; set; } = [];
    public List<string> Recent { get; set; } = [];
    public bool KeepRecent { get; set; } = true;
    /// <summary>Mezclar el historial del portapapeles con el resto. Apagado: solo sale en su categoría.</summary>
    public bool Clipboard { get; set; }
    public bool Web { get; set; } = true;
}

public sealed class CaptureSettings
{
    public string Hotkey { get; set; } = "Win+Alt+S";
    /// <summary>Vacío: «Capturas de NOVA» en Imágenes.</summary>
    public string Folder { get; set; } = "";
    /// <summary>Además de abrir el editor, dejarla ya copiada.</summary>
    public bool Copy { get; set; } = true;
}
