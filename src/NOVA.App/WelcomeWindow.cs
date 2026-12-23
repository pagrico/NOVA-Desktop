using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nova.App.Desktop;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App;

/// <summary>Primer arranque: nada cambia en Windows hasta que el usuario lo elige aquí.</summary>
public sealed class WelcomeWindow : NovaWindow
{
    public WelcomeWindow() : base("", 900, 640)
    {
        Icon = App.IconImage;
        var s = App.Settings; string chosen = "Personal"; var cards = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 26, 0, 18) };
        var about = new Dictionary<string, string> { ["Personal"] = "Reloj, tiempo, calendario y música", ["Trabajo"] = "Tareas, notas y concentración", ["Gaming"] = "Limpio, con monitor del sistema", ["Minimal"] = "Solo el fondo y un dock discreto" };
        void Draw()
        {
            cards.Children.Clear();
            foreach (var w in s.Workspaces)
            {
                var art = new Border { Width = 180, Height = 108, CornerRadius = new(12) }.Res(Border.BackgroundProperty, "Raised"); _ = Thumb(art, w.Look.Wallpaper.Style);
                var text = Make.Text(about.GetValueOrDefault(w.Name, ""), 12, dim: true, wrap: true); text.Width = 180; text.Height = 34;
                var b = Make.Button(w.Name, () => { chosen = w.Name; Draw(); }, ""); b.Padding = new(8); b.Margin = new(4); b.BorderThickness = new(1.5); b.Res(BorderBrushProperty, w.Name == chosen ? "Accent" : "Line"); b.Content = Make.Column(6, art, Make.Text(w.Name, 14.5, bold: true), text); cards.Children.Add(b);
            }
        }
        Draw();
        CheckBox C(string t, bool on) => new() { Content = t, IsChecked = on, Margin = new(0, 5, 0, 5) };
        var icons = C("Ocultar los iconos del escritorio (tus archivos no se mueven)", true); var wall = C("Poner su fondo de pantalla", true); var dock = C("Mostrar el dock", true); var bar = C("Usar el dock y el menú de NOVA en lugar de la barra y la tecla Windows", true); var widgets = C("Mostrar los widgets", true); var start = C("Iniciar NOVA con Windows", true);
        var title = Make.Text("Tu escritorio, en orden", 34, bold: true); title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); title.HorizontalAlignment = HorizontalAlignment.Center;
        var sub = Make.Text("Elige por dónde empezar. Todo se puede cambiar o deshacer después.", 14, dim: true); sub.HorizontalAlignment = HorizontalAlignment.Center; sub.Margin = new(0, 8, 0, 0);
        var options = Make.Column(0, icons, wall, dock, bar, widgets, start); options.HorizontalAlignment = HorizontalAlignment.Center;
        var go = Make.Button("Empezar", () =>
        {
            var w = s.Workspaces.First(x => x.Name == chosen); s.Look = SettingsStore.Clone(w.Look); s.ActiveWorkspace = chosen;
            s.Look.HideDesktopIcons = icons.IsChecked == true || DesktopShell.IconsHidden; s.Look.Dock.Enabled = dock.IsChecked == true; if (wall.IsChecked != true) s.Look.Wallpaper.Mode = WallpaperMode.None; if (widgets.IsChecked != true) foreach (var x in s.Look.Widgets) x.Enabled = false;
            s.ReplaceTaskbar = s.WinKeyMenu = bar.IsChecked == true;
            s.StartWithWindows = start.IsChecked == true; DesktopShell.SetStartup(s.StartWithWindows);
            s.FirstRun = false; App.SaveSettings(); App.ApplyDesktop(); _ = Wallpapers.ApplyAsync(s.Look.Wallpaper);
            Close(); App.OpenFiles(null);
        }, "Primary");
        go.HorizontalAlignment = HorizontalAlignment.Center; go.Padding = new(44, 11, 44, 11);
        go.Margin = new(0, 20, 0, 10); var keys = Make.Text($"Buscar cualquier cosa: {s.Hotkey}      Abrir el explorador: {s.FilesHotkey}", 12.5, dim: true); keys.HorizontalAlignment = HorizontalAlignment.Center; keys.Margin = new(0, 0, 0, 20);
        Content = Make.Scroll(Make.Column(0, title, sub, cards, options, go, keys));
        static async Task Thumb(Border host, string style) { var i = await Task.Run(() => Wallpapers.Render(Wallpapers.Styles.First(x => x.Name == style), 360, 216, 7)); host.Background = new ImageBrush(i) { Stretch = Stretch.UniformToFill }; }
    }
}
