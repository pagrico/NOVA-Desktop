using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Nova.App.Files;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Cambia los modos de pantalla de Lanzadera. Lee sus modos y le pide el cambio con «--modo», igual que los accesos directos que crea ella.</summary>
static class Screens
{
    static string? Test =>
#if DEBUG
        Environment.GetEnvironmentVariable("NOVA_LANZADERA"); // carpeta con una Lanzadera de mentira, para probar sin tocar las pantallas
#else
        null;
#endif
    static string Data => Path.Combine(Test ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lanzadera"), "modos.json");

    /// <summary>null si Lanzadera no está instalada.</summary>
    public static string? Exe
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Lanzadera");
            var exe = Path.Combine(Test ?? key?.GetValue("InstallLocation") as string ?? "", "Lanzadera.exe"); return Path.IsPathFullyQualified(exe) && File.Exists(exe) ? exe : null;
        }
    }

    public static void Open() { if (Exe is { } exe) Launch.Open(exe); }
    public static void Next() { if (Exe is { } exe) Launch.Open(exe, "--siguiente"); }

    /// <summary>null si no se puede leer ahora mismo, por ejemplo porque Lanzadera lo está escribiendo.</summary>
    public static (IReadOnlyList<ScreenMode> Modes, string Active)? Read()
    {
        try { return File.Exists(Data) ? ScreenModes.Parse(File.ReadAllText(Data)) : ([], ""); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static UIElement Build(WidgetWindow w)
    {
        var s = w.Settings; var head = (FrameworkElement)Widgets.Head("\uE7F4", "Pantallas"); var body = new Grid(); var root = Make.Rows((Make.Auto, head), (Make.Star, body));
        DateTime seen = default, asked = default; string wanted = "", failed = "", active = ""; bool? installed = null; IReadOnlyList<ScreenMode> modes = [];

        w.Every(TimeSpan.FromSeconds(1), () =>
        {
            if (wanted.Length > 0 && DateTime.UtcNow - asked > TimeSpan.FromSeconds(20)) { (failed, wanted) = (wanted, ""); Draw(); }
            bool now = Exe is not null; DateTime written; try { written = File.GetLastWriteTimeUtc(Data); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            if (now == installed && written == seen || Read() is not { } r) return; // a medio escribir: se vuelve a mirar en un segundo
            (installed, seen, modes, active) = (now, written, r.Modes, r.Active);
            if (written > asked && active == wanted) wanted = ""; if (active == failed) failed = "";
            Draw();
        });
        body.SizeChanged += (_, _) => Draw(); root.SizeChanged += (_, _) => Head(); w.Restyle = () => { Head(); Draw(); };
        return root;

        void Head() => head.Visibility = s.HideTitle || root.ActualHeight < 100 || root.ActualWidth < 110 ? Visibility.Collapsed : Visibility.Visible; // en un widget bajito el sitio es para los modos
        void Draw()
        {
            body.Children.Clear(); double width = body.ActualWidth, height = body.ActualHeight; if (installed is null || width < 10 || height < 10) return;
            if (installed == false) { body.Children.Add(Note("Instala Lanzadera para cambiar de pantallas desde aquí.", null)); return; }
            if (modes.Count == 0) { body.Children.Add(Note("Crea un modo de pantalla en Lanzadera y aparecerá aquí.", Make.Button("Abrir Lanzadera", Open))); return; }
            var shown = modes.Where(m => !s.Hidden.Contains(m.Id)).ToList(); if (shown.Count == 0) { body.Children.Add(Note("Has ocultado todos los modos.", Make.Button("Personalizar", () => CustomizeWindow.Show(s, "Pantallas")))); return; }
            var t = ModeTiles.Fit(width, height, shown.Count, !s.HideNames); var tiles = new Canvas(); body.Children.Add(tiles);
            if (t.Names) t = t with { Font = Math.Max(10, t.Font * Math.Min(1, NameRoom(t) / shown.Max(m => { var n = Make.Text(m.Name, t.Font, bold: true); n.Measure(new(double.PositiveInfinity, double.PositiveInfinity)); return Math.Max(1, n.DesiredSize.Width + 1); }))) }; // la misma letra en todos, la que deja entero el nombre más largo
            for (int i = 0; i < shown.Count; i++)
            {
                var m = shown[i]; var card = Card(m, t, m.Id == active, m.Id == wanted ? "Cambiando…" : m.Id == failed ? "Sin respuesta" : null, () => Switch(m));
                Canvas.SetLeft(card, i % t.Columns * (t.Width + ModeTiles.Gap)); Canvas.SetTop(card, i / t.Columns * (t.Height + ModeTiles.Gap)); tiles.Children.Add(card);
            }
        }
        void Switch(ScreenMode m)
        {
            if (wanted.Length > 0 || Exe is not { } exe) return;
            (wanted, failed, asked) = (m.Id, "", DateTime.UtcNow); Draw(); Launch.Open(exe, $"--modo \"{m.Id}\"");
        }
    }

    static double NameRoom(ModeTiles t) => Math.Max(10, t.Wide ? t.Width - t.Pad * 3 - t.ArtWidth : t.Width - 12);

    static UIElement Note(string text, UIElement? action)
    {
        var t = Make.Text(text, 13, dim: true, wrap: true); if (action is null) return t; ((FrameworkElement)action).HorizontalAlignment = HorizontalAlignment.Left; return Make.Scroll(Make.Column(10, t, action));
    }

    static Button Card(ScreenMode m, ModeTiles t, bool on, string? state, Action click)
    {
        var color = Theme.Parse(m.Color); color.A = 255; Brush Tone(byte alpha) => new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        var art = new Canvas { Width = t.ArtWidth, Height = t.ArtHeight, Opacity = on ? 1 : 0.85 };
        if (m.Screens.Count > 0)
        {
            double left = m.Screens.Min(s => s.X), top = m.Screens.Min(s => s.Y), wide = m.Screens.Max(s => s.X + s.Width) - left, high = m.Screens.Max(s => s.Y + s.Height) - top, k = Math.Min(Math.Min(t.ArtWidth / wide, t.ArtHeight / high), 96 / m.Screens.Max(s => s.Height)), gap = Math.Clamp(t.ArtHeight * 0.05, 2, 5);
            foreach (var s in m.Screens)
            {
                double w = Math.Max(5, s.Width * k - gap), h = Math.Max(4, s.Height * k - gap);
                var b = new Border { Width = w, Height = h, CornerRadius = new(Math.Clamp(h * 0.12, 2, 7)), BorderThickness = new(1.5), BorderBrush = Tone(255), Background = Tone((byte)(s.Primary ? 235 : 70)) };
                Canvas.SetLeft(b, (t.ArtWidth - wide * k) / 2 + (s.X - left) * k + gap / 2); Canvas.SetTop(b, (t.ArtHeight - high * k) / 2 + (s.Y - top) * k + gap / 2); art.Children.Add(b);
            }
        }
        var inside = new StackPanel { Orientation = t.Wide ? Orientation.Horizontal : Orientation.Vertical, HorizontalAlignment = t.Names && t.Wide ? HorizontalAlignment.Left : HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new(t.Wide ? t.Pad : 0, 0, t.Wide ? t.Pad : 0, 0), Children = { art } };
        if (t.Names)
        {
            var name = Make.Text(state ?? m.Name, t.Font, bold: on); name.HorizontalAlignment = t.Wide ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            name.Margin = t.Wide ? new(t.Pad, 0, 0, 0) : new(0, t.Pad * 0.7, 0, 0); name.MaxWidth = NameRoom(t); inside.Children.Add(name);
        }
        // Los no activos llevan un velo del color del texto: se distinguen igual con tema claro, oscuro o sin fondo.
        var plate = new Border { BorderThickness = new(2), BorderBrush = on || state is not null ? Tone(255) : Brushes.Transparent }.Res(Border.CornerRadiusProperty, "RadiusS"); if (on || state is not null) plate.Background = Tone((byte)(on ? 70 : 34)); else { plate.Res(Border.BackgroundProperty, "Text"); plate.Opacity = 0.08; }
        var b2 = Make.Button(on ? m.Name + ", activo" : state is null ? "Cambiar a " + m.Name : $"{m.Name}, {state}", click, ""); b2.Width = t.Width; b2.Height = t.Height; b2.Padding = new(0); b2.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b2.Content = new Grid { Height = t.Height, Children = { plate, inside } };
        b2.ToolTip = string.Join("\n", new[] { m.Name }.Concat(m.Screens.Select(s => s.Name + (s.Primary ? " (principal)" : ""))).Append(m.Hotkey).Where(x => x.Length > 0));
        return b2;
    }
}
