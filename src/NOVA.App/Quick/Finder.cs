using System.IO;
using System.Windows;
using Nova.App.Clips;
using Nova.App.Desktop;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.Core;
using Nova.Core.Quick;

namespace Nova.App.Quick;

enum Kind { Calc, App, Media, Tool, Nova, File, Folder, Clip, Windows, Web, Favorite, Recent, Usual }

/// <param name="Key">Con qué se recuerda: ruta, aplicación o «cmd:nombre». null: no se recuerda.</param>
sealed record Result(Kind Kind, string Title, string Subtitle, string Glyph, int Score, Action Run, string? Key = null, string? IconPath = null, string? FilePath = null, Clip? Clip = null);

/// <summary>Lo que encuentra el buscador, por categorías. Trabaja sobre los índices en memoria y fuera del hilo de la interfaz.</summary>
static class Finder
{
    /// <summary>Categorías que se pueden elegir, y la palabra que las elige al escribirla.</summary>
    public static readonly (string Mode, string Name)[] Modes = [("", "Todo"), ("app", "Aplicaciones"), ("file", "Archivos"), ("folder", "Carpetas"), ("media", "Multimedia"), ("system", "NOVA y Windows"), ("clip", "Portapapeles"), ("web", "Web"), ("calc", "Cálculo")];

    public static string Title(Kind k) => k switch
    {
        Kind.Calc => "Cálculo", Kind.App => "Aplicaciones", Kind.Media => "Multimedia", Kind.Tool => "Herramientas", Kind.Nova => "NOVA", Kind.File => "Archivos", Kind.Folder => "Carpetas", Kind.Clip => "Portapapeles", Kind.Windows => "Windows", Kind.Web => "Web", Kind.Favorite => "Favoritos", Kind.Recent => "Recientes", _ => "Lo que más usas",
    };
    static int Room(Kind k) => k switch { Kind.App => 5, Kind.Media => 4, Kind.File => 5, Kind.Folder => 3, Kind.Tool => 4, Kind.Nova => 4, Kind.Windows => 3, Kind.Clip => 3, _ => 8 };

    /// <summary>Lo que necesita una búsqueda, copiado para poder leerlo desde otro hilo.</summary>
    public sealed record Context(Dictionary<string, int> Usage, List<Clip> Clips, List<string> Favorites, List<string> Recent, bool ClipsInAll, bool Web);
    public static Context Now() => new(new(App.Settings.Usage), [.. ClipboardHistory.Items], [.. App.Settings.Search.Favorites], [.. App.Settings.Search.Recent], App.Settings.Search.Clipboard, App.Settings.Search.Web);

    public static List<Result> Search(string q, string mode, Context c)
    {
        var f = Fuzzy.Fold(q); var all = new List<Result>(); bool typed = f.Length > 0, everything = mode.Length == 0;
        bool In(string m) => everything || mode == m;
        int Boost(string? key) => key is not null && c.Usage.TryGetValue(key, out var n) ? Math.Min(250, 40 + n * 12) : 0;
        if (!typed && everything) return Home(c);

        if (typed && In("calc") && Calculator.TryEvaluate(q, out var value) && (mode == "calc" || q.AsSpan().IndexOfAny("+-*/^%(×÷") >= 0))
        { var s = value.ToString("#,0.##########", System.Globalization.CultureInfo.CurrentCulture); all.Add(new(Kind.Calc, s, "Intro copia el resultado", "\uE8EF", 5000, () => ClipboardHistory.Copy(value.ToString("0.##########", System.Globalization.CultureInfo.CurrentCulture)))); }
        if (typed && In("calc") && Nova.Core.Tools.Units.Parse(q) is { } unit)
        { var s = Nova.Core.Tools.Units.Show(unit.Result); all.Add(new(Kind.Calc, $"{s} {unit.To.Symbol}", $"{unit.From.Name} a {unit.To.Name.ToLower()} · Intro copia el resultado", "\uE9D2", 5000, () => ClipboardHistory.Copy(s))); }
        if (mode == "clip" || everything && c.ClipsInAll && f.Length >= 2)
            all.AddRange(c.Clips.Where(x => !typed || x.Text.Contains(q, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Pinned).Take(40).Select((x, i) => new Result(Kind.Clip, x.Text.Length > 160 ? x.Text[..160] : x.Text, (x.Pinned ? "Fijado · " : "") + $"{x.When:HH:mm} · Intro lo pega", x.Image is not null ? "\uEB9F" : x.Files is not null ? "\uE8B7" : "\uE8C8", 280 - i, () => ClipboardHistory.Paste(x), Clip: x)));
        // Las erratas solo se perdonan si nada se parece de verdad: si no, «dock» sacaría también «Donkey».
        if (!Collect(Fuzzy.Score) && typed) Collect(Fuzzy.Typo);
        if (typed && (mode == "web" || everything && c.Web))
        {
            bool url = Uri.TryCreate(q.Contains("://") ? q : "https://" + q, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u!.Host.Contains('.') && !q.Contains(' ') && u.Host.Split('.')[^1].Length >= 2 && u.Host.Split('.')[^1].All(char.IsLetter);
            if (url) all.Add(new(Kind.Web, $"Abrir {u!.Host}", u.AbsoluteUri, "\uE774", mode == "web" ? 3000 : 420, () => Launch.Open(u.AbsoluteUri)));
            all.Add(new(Kind.Web, $"Buscar «{q}» en la web", "Se abre en tu navegador", "\uE721", 5, () => Launch.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(q))));
        }
        // Las categorías van por su mejor resultado, así lo primero de la lista es siempre lo que más se parece.
        return [.. all.DistinctBy(r => r.Key ?? r.Title + r.Score).GroupBy(r => r.Kind).OrderByDescending(g => g.Max(r => r.Score)).SelectMany(g => g.OrderByDescending(r => r.Score).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).Take(everything ? Room(g.Key) : 60))];

        bool Collect(Func<string, string, int> match)
        {
            bool good = false; int Rate(string folded) { int s = typed ? match(folded, f) : 1; good |= s >= 300; return s; }
            if (In("app")) foreach (var a in Index.Apps) if (Rate(a.Folded) is > 0 and var s) all.Add(OfApp(a, s + 60 + Boost(a.Path)));
            if (In("media") && f.Length >= 2)
            {
                var found = new List<(int Score, Nova.Core.Media.MediaItem Item)>(); foreach (var i in Media.Library.Items) if (!(everything && i.Kind == Nova.Core.Media.MediaKind.Photo) && Rate(i.Folded) is >= 200 and var s) found.Add((s, i));
                all.AddRange(found.OrderByDescending(x => x.Score).Take(80).Select(x => new Result(Kind.Media, x.Item.Title, x.Item.Subtitle, Media.MediaWindow.GlyphOf(x.Item.Kind), x.Score - 40 + Boost(x.Item.Path), () => Application.Current.Dispatcher.BeginInvoke(() => Media.MediaWindow.Play([x.Item.Path])), x.Item.Path, FilePath: x.Item.Path)));
            }
            if (In("system")) foreach (var m in Commands()) if (Math.Max(Rate(Fuzzy.Fold(m.Name)), typed ? Rate(m.Words) - 60 : 0) is > 0 and var s) all.Add(OfCommand(m, s + Boost("cmd:" + m.Name)));
            if ((In("file") || mode == "folder") && f.Length >= 2)
            {
                var found = new List<(int Score, IndexedFile File)>();
                foreach (var e in Index.Files) if ((mode != "folder" || e.IsFolder) && (mode != "file" || !e.IsFolder) && Rate(e.Folded) is >= 200 and var s) found.Add((s, e));
                // El uso se mira solo en los mejores: hacerlo en todos obligaría a montar cada ruta.
                all.AddRange(found.OrderByDescending(x => x.Score).Take(200).Select(x => OfFile(Path.Combine(x.File.Folder, x.File.Name), x.File.IsFolder, x.Score - 90)).Select(r => r with { Score = r.Score + Boost(r.Key) }));
            }
            return good;
        }
    }

    static Result OfApp(IndexedApp a, int score = 0) => new(Kind.App, a.Name, "Aplicación", "\uE7C3", score, () => Launch.Open(a.Path), a.Path, IconPath: a.Path);
    static Result OfCommand((string Name, string Sub, string Glyph, string Words, Action Run) m, int score = 0) => new(m.Sub == "Windows" || m.Sub == "Configuración de Windows" ? Kind.Windows : m.Sub.StartsWith("Herramienta") ? Kind.Tool : Kind.Nova, m.Name, m.Sub, m.Glyph, score, m.Run, "cmd:" + m.Name);
    static Result OfFile(string path, bool folder, int score = 0) => new(folder ? Kind.Folder : Kind.File, Path.GetFileName(path) is { Length: > 0 } n ? n : path, Path.GetDirectoryName(path) ?? "", folder ? "\uE8B7" : "\uE8A5", score, () => { if (folder) App.OpenFiles(path); else { App.RememberRecent(path); Launch.Open(path); } }, path, IconPath: folder ? null : path, FilePath: path);

    /// <summary>Lo que sale antes de escribir nada.</summary>
    static List<Result> Home(Context c)
    {
        var apps = Index.Apps.DistinctBy(a => a.Path).ToDictionary(a => a.Path); var commands = Commands().DistinctBy(m => m.Name).ToDictionary(m => "cmd:" + m.Name);
        Result? Find(string key, Kind kind) => (apps.TryGetValue(key, out var a) ? OfApp(a) : commands.TryGetValue(key, out var m) ? OfCommand(m) : key.StartsWith("cmd:") || key.StartsWith("shell:") ? null : Directory.Exists(key) ? OfFile(key, true) : File.Exists(key) ? OfFile(key, false) : null) is { } r ? r with { Kind = kind } : null;
        var list = c.Favorites.Select(k => Find(k, Kind.Favorite)).OfType<Result>().ToList(); var seen = list.Select(r => r.Key).ToHashSet();
        list.AddRange(c.Recent.Where(seen.Add).Select(k => Find(k, Kind.Recent)).OfType<Result>().Take(6));
        list.AddRange(c.Usage.OrderByDescending(u => u.Value).Select(u => u.Key).Where(seen.Add).Select(k => Find(k, Kind.Usual)).OfType<Result>().Take(5)); return list;
    }

    static IEnumerable<(string Name, string Sub, string Glyph, string Words, Action Run)> Commands()
    {
        void Ui(Action a) => Application.Current.Dispatcher.BeginInvoke(a);
        foreach (var m in Modules.All) yield return (m.Name, m.About, m.Glyph, m.Words, () => Ui(m.Open));
        foreach (var t in Tools.Toolbox.All) yield return (t.Name, "Herramienta · " + t.About, t.Glyph, t.Words, () => Ui(() => Tools.Toolbox.Open(t.Id)));
        foreach (var l in App.Settings.Windows.All) yield return ($"Repartir ventanas: {l.Name}", "En el monitor del ratón", "\uE737", "diseno layout " + Fuzzy.Fold(l.Name), () => Ui(() => { var c = System.Windows.Forms.Cursor.Position; _ = Nova.App.Arrange.WindowManager.ArrangeAsync(Displays.At(c), l); }));
        foreach (var p in App.Settings.Windows.Profiles) yield return ($"Colocar ventanas: {p.Name}", "Perfil de NOVA Ventanas", "\uE737", "perfil " + Fuzzy.Fold(p.Name), () => Ui(() => _ = Nova.App.Arrange.WindowManager.Apply(p)));
        foreach (var p in SettingsWindow.Pages) yield return ($"Ajustes: {p.Name}", "Ajustes de NOVA", p.Glyph, "ajustes " + p.Words, () => Ui(() => App.ShowSettings(p.Name)));
        foreach (var p in App.Settings.Connect.Places.Where(p => !NetPath.IsHost(p.Path))) yield return (p.Name, "NOVA Connect · " + p.Path, NetPath.IsNetwork(p.Path) ? "\uE8CE" : "\uE8B7", "abrir carpeta red " + Fuzzy.Fold(p.Path), () => Ui(() => App.OpenFiles(p.Path)));
        yield return ("Dejar las ventanas como estaban", "Deshace la última colocación", "\uE7A7", "deshacer ventanas undo", () => Ui(() => _ = Nova.App.Arrange.WindowManager.UndoAsync()));
        yield return ("Ordenar el escritorio", "Agrupa los archivos sueltos en carpetas", "\uE8CB", "organizar limpiar desktop", () => new Tools.OrganizeWindow(null, KnownFolders.All[0].Path).ShowDialog());
        yield return ("Ordenar Descargas", "Agrupa los archivos sueltos en carpetas", "\uE896", "organizar limpiar downloads", () => new Tools.OrganizeWindow(null, KnownFolders.Downloads).ShowDialog());
        yield return ("Mostrar u ocultar iconos del escritorio", "NOVA", "\uE7F4", "iconos escritorio", () => { App.Settings.Look.HideDesktopIcons = !DesktopShell.IconsHidden; App.SaveSettings(); App.ApplyDesktop(); });
        yield return ("Reparar el escritorio", "Vuelve a montar el dock, los widgets y la tecla Windows", "\uE90F", "arreglar dock barra no sale falla reiniciar", () => Ui(App.Repair));
        yield return ("Siguiente fondo", "Cambia el fondo de pantalla", "\uEB9F", "wallpaper fondo", () => Wallpapers.Next());
        foreach (var w in App.Settings.Workspaces) yield return ($"Espacio {w.Name}", "Cambiar de espacio de trabajo", "\uE821", "perfil workspace " + Fuzzy.Fold(w.Name), () => App.SwitchWorkspace(w.Name));
        foreach (var p in Power.All) yield return (p.Name, "Windows", p.Glyph, p.Words, p.Run);
        yield return ("Centro de control", "Audio, Bluetooth, brillo y segundo plano", "\uE9E9", "volumen brillo bandeja iconos", () => Ui(App.ToggleCenter));
        yield return ("Mostrar la barra de Windows un momento", "Vuelve a ocultarse a los 20 segundos", "\uE75B", "taskbar barra de tareas bandeja", Taskbar.Peek);
        yield return ("Administrador de tareas", "Windows", "\uE9D9", "task manager procesos", () => Launch.Open("taskmgr.exe"));
        yield return ("Configuración de Windows", "Windows", "\uE713", "settings ajustes", () => Launch.Open("ms-settings:"));
        yield return ("Pantalla", "Configuración de Windows", "\uE7F4", "monitor resolucion display", () => Launch.Open("ms-settings:display"));
        yield return ("Sonido", "Configuración de Windows", "\uE767", "audio volumen", () => Launch.Open("ms-settings:sound"));
        yield return ("Bluetooth", "Configuración de Windows", "\uE702", "dispositivos", () => Launch.Open("ms-settings:bluetooth"));
        yield return ("Red e Internet", "Configuración de Windows", "\uE968", "wifi network", () => Launch.Open("ms-settings:network"));
        yield return ("Aplicaciones instaladas", "Configuración de Windows", "\uE71D", "desinstalar programas", () => Launch.Open("ms-settings:appsfeatures"));
        yield return ("Windows Update", "Configuración de Windows", "\uE895", "actualizar", () => Launch.Open("ms-settings:windowsupdate"));
        yield return ("Panel de control", "Windows", "\uE770", "control panel", () => Launch.Open("control.exe"));
        yield return ("Terminal", "En tu carpeta de usuario", "\uE756", "cmd powershell consola", () => Launch.Terminal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        yield return ("Papelera de reciclaje", "Ver, restaurar o vaciar", "\uE74D", "recycle bin borrados", () => App.OpenFiles(FilePane.BinPath));
    }
}
