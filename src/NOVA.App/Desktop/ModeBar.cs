using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Tarjetas con miniatura de cada espacio de trabajo. Las usan la barra superior y el menú.</summary>
static class Modes
{
    static readonly Dictionary<string, ImageSource?> Pictures = [];

    public static string Glyph(string name) => name.ToLowerInvariant() switch
    {
        var n when n.Contains("gam") || n.Contains("jueg") || n.Contains("jug") => "\uE7FC", var n when n.Contains("trab") || n.Contains("work") || n.Contains("ofic") => "\uE821",
        var n when n.Contains("min") || n.Contains("conc") || n.Contains("foc") => "\uE708", var n when n.Contains("cine") || n.Contains("multi") || n.Contains("mús") => "\uE8B2", var n when n.Contains("pers") || n.Contains("casa") => "\uE80F", _ => "\uE790",
    };

    /// <summary>El fondo del espacio en pequeño; null si no cambia el fondo o no se puede leer.</summary>
    internal static async Task<ImageSource?> Picture(WallpaperChoice s)
    {
        var (mode, path, style) = (s.Mode, s.Path, s.Style); var key = $"{mode}|{path}|{style}"; if (Pictures.TryGetValue(key, out var done)) return done;
        var image = await Task.Run(() =>
        {
            try
            {
                if (mode == WallpaperMode.Generated) { var r = Wallpapers.Render(Wallpapers.Styles.FirstOrDefault(x => x.Name == style) ?? Wallpapers.Styles[0], 288, 162, 7); r.Freeze(); return (ImageSource)r; }
                var file = mode == WallpaperMode.Folder && Directory.Exists(path) ? Directory.EnumerateFiles(path).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp").Order().FirstOrDefault() : mode == WallpaperMode.Image ? path : mode == WallpaperMode.Video && File.Exists(path) ? Wallpapers.StillOf(path) : null;
                if (file is null || !File.Exists(file)) return null;
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 288; b.UriSource = new(file); b.EndInit(); b.Freeze(); return b;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException) { Log.Info("Miniatura del espacio: " + ex.Message); return null; }
        });
        if (image is not null) Pictures[key] = image; // la de un vídeo puede no estar hecha todavía
        return image;
    }

    public static Button Card(Workspace w, double width, Action? after = null)
    {
        bool on = w.Name == App.Settings.ActiveWorkspace; var look = on ? App.Settings.Look : w.Look; var accent = Theme.Parse(look.Accent); accent.A = 255; var ground = Theme.All.FirstOrDefault(t => t.Name == look.Theme) is { Bg.Length: > 0 } p ? Theme.Parse(p.Bg) : Theme.Parse(look.CustomBackground); ground.A = 255;
        var picture = new Border { CornerRadius = new(9), Background = new LinearGradientBrush(ground, accent, 40) };
        _ = Fill(); async Task Fill() { if (await Picture(look.Wallpaper) is { } i) picture.Background = new ImageBrush(i) { Stretch = Stretch.UniformToFill }; }
        var chip = new Border { Width = 26, Height = 26, CornerRadius = new(13), Background = new SolidColorBrush(accent), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(6), Child = new TextBlock { Text = Glyph(w.Name), FontFamily = (FontFamily)Application.Current.Resources["Glyphs"], FontSize = 13, Foreground = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) > 140 ? Brushes.Black : Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var frame = new Border { Height = Math.Round(width * 0.56), CornerRadius = new(12), Padding = new(2), BorderThickness = new(2), BorderBrush = on ? new SolidColorBrush(accent) : Brushes.Transparent, Child = new Grid { Children = { picture, chip } } };
        var name = Make.Text(w.Name, 12, dim: !on, bold: on); name.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Make.Button(on ? w.Name + ", activo" : "Cambiar a " + w.Name, () => { after?.Invoke(); App.SwitchWorkspace(w.Name); }, ""); b.Width = width; b.Padding = new(2, 2, 2, 5); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Content = Make.Column(5, frame, name);
        return b;
    }
}

/// <summary>Barra del borde superior para cambiar de espacio. Es parte del escritorio: las ventanas la tapan y no molesta a pantalla completa.</summary>
sealed class ModeBar : Window
{
    /// <summary>Alto que los widgets dejan libre arriba.</summary>
    public const double Room = 44;
    static ModeBar? bar;
    readonly StackPanel small = new() { Orientation = Orientation.Horizontal, Margin = new(5) }, big = new() { Orientation = Orientation.Horizontal, Margin = new(8), Opacity = 0, IsHitTestVisible = false };
    readonly Border plate = new() { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, BorderThickness = new(1), CornerRadius = new(19), ClipToBounds = true };
    readonly DispatcherTimer close; bool open;

    public static void Apply()
    {
        if (!App.Settings.ModeBar) { bar?.Close(); bar = null; return; }
        if (bar is null) { bar = new(); bar.Show(); }
        bar.Draw(); bar.Place();
    }

    ModeBar()
    {
        Title = "NOVA Modos"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Left = Top = 0; Height = 150; Width = 400;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; UseLayoutRounding = true;
        plate.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "GlassLine"); plate.Child = new Grid { Children = { small, big } }; Content = plate;
        small.HorizontalAlignment = big.HorizontalAlignment = HorizontalAlignment.Center; small.VerticalAlignment = big.VerticalAlignment = VerticalAlignment.Top;
        close = new() { Interval = TimeSpan.FromMilliseconds(350) }; close.Tick += (_, _) => { close.Stop(); if (!plate.IsMouseOver && plate.ContextMenu?.IsOpen != true) Size(false); };
        plate.MouseEnter += (_, _) => { close.Stop(); Size(true); }; plate.MouseLeave += (_, _) => close.Start();
        plate.ContextMenu = new(); plate.ContextMenuOpening += (_, e) => { e.Handled = true; Make.Menu(Make.Sub("Añadir al escritorio", "\uE710", [.. Widgets.AddItems()]), Make.Item("Editar los espacios…", () => App.ShowSettings("Espacios"), "\uE713"), Make.Item("Ocultar esta barra", () => { App.Settings.ModeBar = false; App.SaveSettings(); App.ApplyDesktop(); }, "\uE711")).IsOpen = true; };
        DesktopLayer.Attach(this, false);
    }

    void Draw()
    {
        small.Children.Clear(); big.Children.Clear();
        foreach (var w in App.Settings.Workspaces)
        {
            bool on = w.Name == App.Settings.ActiveWorkspace; var accent = Theme.Parse((on ? App.Settings.Look : w.Look).Accent); accent.A = 255;
            var glyph = Make.Glyph(Modes.Glyph(w.Name), 13, on ? "OnAccent" : "Dim"); var name = Make.Text(w.Name, 12, bold: true); name.Res(TextBlock.ForegroundProperty, "OnAccent");
            var chip = new Border { CornerRadius = new(14), Height = 28, MinWidth = 28, Padding = on ? new(11, 0, 12, 0) : new(7, 0, 7, 0), Child = on ? Make.Row(7, glyph, name) : glyph }; if (on) chip.Background = new SolidColorBrush(accent);
            small.Children.Add(chip); big.Children.Add(Modes.Card(w, 132));
        }
        var edit = Make.Icon("\uE713", "Editar los espacios", () => App.ShowSettings("Espacios"), 14); edit.VerticalAlignment = VerticalAlignment.Center; edit.Margin = new(4, 0, 2, 0); big.Children.Add(edit);
        Size(open, false);
    }

    void Size(bool expand, bool animate = true)
    {
        open = expand; var (show, hide) = expand ? (big, small) : (small, big); show.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        double w = show.DesiredSize.Width + 2, h = show.DesiredSize.Height + 2; big.IsHitTestVisible = expand; var ms = TimeSpan.FromMilliseconds(animate && App.Settings.Animations && IsLoaded ? 220 : 0);
        void To(FrameworkElement e, DependencyProperty p, double from, double to) => e.BeginAnimation(p, new DoubleAnimation(from, to, ms) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        To(plate, WidthProperty, plate.ActualWidth, w); To(plate, HeightProperty, plate.ActualHeight, h); To(show, OpacityProperty, show.Opacity, 1); To(hide, OpacityProperty, hide.Opacity, 0);
    }

    /// <summary>La ventana mide siempre lo que ocupa abierta; lo transparente deja pasar los clics.</summary>
    void Place()
    {
        var screen = System.Windows.Forms.Screen.PrimaryScreen!; var area = screen.WorkingArea; var h = new WindowInteropHelper(this).EnsureHandle(); double dpi = Native.DpiOf(screen);
        big.Measure(new(double.PositiveInfinity, double.PositiveInfinity)); int width = (int)Math.Min(area.Width, (big.DesiredSize.Width + 40) * dpi);
        Native.MoveToMonitor(h, area); Native.SetWindowPos(h, 0, area.Left + (area.Width - width) / 2, area.Top + (int)((WidgetLayout.DockRoom(screen, DockEdge.Top) + 10) * dpi), width, (int)(150 * dpi), Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }
}
