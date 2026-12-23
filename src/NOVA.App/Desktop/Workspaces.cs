using System.Windows;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Espacios de trabajo incluidos. El usuario puede guardar el suyo con el aspecto que tenga en ese momento.</summary>
static class Workspaces
{
    public static List<Workspace> Defaults()
    {
        var dock = DefaultDock();
        Look L(string theme, string wallpaper, bool hide, params string[] widgets) => new()
        {
            Theme = theme, Accent = Ui.Theme.All.First(t => t.Name == theme).Accent, HideDesktopIcons = hide, Dock = SettingsStore.Clone(dock), Widgets = Layout(widgets), Wallpaper = new() { Mode = WallpaperMode.Generated, Style = wallpaper },
        };
        var gaming = L("Cyber", "Neón", true, "system"); gaming.Dock.Hide = DockHide.Always;
        var minimal = L("Minimal Dark", "Grafito", true); minimal.Dock.IconSize = 40; minimal.Dock.ShowRunning = false; minimal.Dock.Opacity = 0.45;
        return
        [
            new() { Name = "Personal", Look = L("Minimal Dark", "Aurora", true, "clock", "weather", "calendar", "media") },
            new() { Name = "Trabajo", Look = L("Midnight", "Montañas", true, "clock", "calendar", "todo", "notes", "pomodoro") },
            new() { Name = "Gaming", Look = gaming },
            new() { Name = "Minimal", Look = minimal },
        ];
    }

    /// <summary>Columna a la derecha del monitor principal; si no cabe, sigue en otra a su izquierda.</summary>
    static List<WidgetSettings> Layout(string[] types)
    {
        var area = SystemParameters.WorkArea; double x = area.Right - 330, y = area.Top + 30; var list = new List<WidgetSettings>();
        var heights = new Dictionary<string, double> { ["clock"] = 125, ["calendar"] = 290, ["weather"] = 210, ["notes"] = 195, ["todo"] = 240, ["pomodoro"] = 250, ["system"] = 190, ["media"] = 130 };
        foreach (var t in types) { double h = heights.GetValueOrDefault(t, 200); if (y + h > area.Bottom - 40) { y = area.Top + 30; x -= 320; } list.Add(new() { Type = t, Enabled = true, X = x, Y = y }); y += h + 20; }
        return list;
    }

    /// <summary>Empieza con lo que el usuario ya tiene anclado en su barra de tareas.</summary>
    static DockSettings DefaultDock()
    {
        var d = new DockSettings { Items = { new() { Path = "nova:files", Name = "NOVA Files" }, new() { Path = "nova:quick", Name = "Buscar" } } };
        var pins = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if (System.IO.Directory.Exists(pins))
            foreach (var f in System.IO.Directory.GetFiles(pins, "*.lnk").Where(f => !System.IO.Path.GetFileName(f).Contains("Explorer", StringComparison.OrdinalIgnoreCase)).Take(12)) d.Items.Add(new() { Path = f, Name = System.IO.Path.GetFileNameWithoutExtension(f) });
        d.Items.Add(new() { Separator = true }); d.Items.Add(new() { Path = KnownFolders.Downloads, Name = "Descargas" }); d.Items.Add(new() { Path = "nova:settings", Name = "Ajustes de NOVA" });
        return d;
    }
}
