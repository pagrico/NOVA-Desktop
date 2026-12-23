using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

    public static UIElement Build(WidgetWindow w)
    {
        var state = Make.Text("", 12, dim: true); var body = new ContentControl { Focusable = false };
        DateTime seen = default, asked = default; string wanted = ""; bool? installed = null;

        w.Every(TimeSpan.FromSeconds(1), () =>
        {
            if (wanted.Length > 0 && DateTime.UtcNow - asked > TimeSpan.FromSeconds(20)) { wanted = ""; state.Text = "Lanzadera no ha respondido"; }
            bool now = Exe is not null; DateTime written; try { written = File.GetLastWriteTimeUtc(Data); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            if (now == installed && written == seen) return;
            if (!now) { installed = now; body.Content = Note("Instala Lanzadera para cambiar de pantallas desde aquí.", null); return; }
            (IReadOnlyList<ScreenMode> Modes, string Active)? read;
            try { read = File.Exists(Data) ? ScreenModes.Parse(File.ReadAllText(Data)) : ([], ""); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            if (read is not { } r) return; // a medio escribir: se vuelve a mirar en un segundo
            (installed, seen) = (now, written);
            if (written > asked && r.Active == wanted) { wanted = ""; state.Text = ""; }
            if (r.Modes.Count == 0) { body.Content = Note("Crea un modo de pantalla en Lanzadera y aparecerá aquí.", Make.Button("Abrir Lanzadera", Open)); return; }
            var grid = new UniformGrid { Columns = Math.Min(3, r.Modes.Count) }; foreach (var m in r.Modes) grid.Children.Add(Card(m, m.Id == r.Active, () => Switch(m))); body.Content = grid;
        });
        return Make.Column(0, Widgets.Head("\uE7F4", "Pantallas", state), body);

        void Switch(ScreenMode m)
        {
            if (wanted.Length > 0 || Exe is not { } exe) return;
            (wanted, asked, state.Text) = (m.Id, DateTime.UtcNow, "Cambiando…"); Launch.Open(exe, $"--modo \"{m.Id}\"");
        }
    }

    static UIElement Note(string text, UIElement? action) { var t = Make.Text(text, 13, dim: true, wrap: true); t.Width = 230; return action is null ? t : Make.Column(10, t, action); }

    static Button Card(ScreenMode m, bool on, Action click)
    {
        var color = Theme.Parse(m.Color); color.A = 255; var brush = new SolidColorBrush(color); const double Width = 92, Height = 46;
        var drawing = new Canvas { Width = Width, Height = Height };
        if (m.Screens.Count > 0)
        {
            double left = m.Screens.Min(s => s.X), top = m.Screens.Min(s => s.Y), wide = m.Screens.Max(s => s.X + s.Width) - left, high = m.Screens.Max(s => s.Y + s.Height) - top, k = Math.Min(Width / wide, Height / high);
            foreach (var s in m.Screens)
            {
                var b = new Border { Width = Math.Max(4, s.Width * k - 3), Height = Math.Max(4, s.Height * k - 3), CornerRadius = new(4), BorderThickness = new(1.5), BorderBrush = brush, Background = new SolidColorBrush(Color.FromArgb((byte)(s.Primary ? 190 : 50), color.R, color.G, color.B)) };
                Canvas.SetLeft(b, (Width - wide * k) / 2 + (s.X - left) * k + 1.5); Canvas.SetTop(b, (Height - high * k) / 2 + (s.Y - top) * k + 1.5); drawing.Children.Add(b);
            }
        }
        var name = Make.Text(m.Name, 12, dim: !on, bold: on); name.HorizontalAlignment = HorizontalAlignment.Center; name.MaxWidth = 109;
        var plate = new Border { CornerRadius = new(12), Padding = new(2, 10, 2, 8), BorderThickness = new(1.5), BorderBrush = on ? brush : Brushes.Transparent, Background = new SolidColorBrush(Color.FromArgb((byte)(on ? 46 : 14), color.R, color.G, color.B)), Child = Make.Column(8, drawing, name) };
        var button = Make.Button(on ? m.Name + ", activo" : "Cambiar a " + m.Name, click, ""); button.Width = 116; button.Margin = new(3); button.Padding = new(0); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Content = plate;
        button.ToolTip = string.Join("\n", m.Screens.Select(s => s.Name + (s.Primary ? " (principal)" : "")).Append(m.Hotkey).Where(t => t.Length > 0)) is { Length: > 0 } tip ? tip : null;
        return button;
    }
}
