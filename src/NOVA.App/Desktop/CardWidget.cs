using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Nova.App.Files;
using Nova.App.Quick;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Tarjeta que abre una sola cosa: una web en el navegador, una aplicación, un archivo o una carpeta. Su tipo guardado es «web» porque empezó siendo solo eso.</summary>
static class Cards
{
    static List<WidgetSettings> All => App.Settings.Look.Widgets;
    public static bool Shown(string url) => All.Any(w => w.Type == "web" && w.Enabled && w.Url.Equals(url, StringComparison.OrdinalIgnoreCase));

    public static void Add(string url, string name)
    {
        var w = All.FirstOrDefault(w => w.Type == "web" && w.Url.Equals(url, StringComparison.OrdinalIgnoreCase)); if (w is null) All.Add(w = new() { Type = "web", Url = url, Group = name });
        w.Enabled = true; WidgetLayout.Fit(w); App.SaveSettings(); App.ApplyDesktop();
    }
    public static void Remove(string url) { All.RemoveAll(w => w.Type == "web" && w.Url.Equals(url, StringComparison.OrdinalIgnoreCase)); App.SaveSettings(); App.ApplyDesktop(); }

    /// <summary>Pide una dirección hasta que sea válida; null si se cancela.</summary>
    public static string? Ask(string initial = "")
    {
        while (Dialogs.Prompt(null, "Dirección de la web", "Escríbela o pégala. Puede ser una página concreta, como un canal o una lista:", initial) is { } text)
        {
            if (WebLinks.Normalize(text) is { } url) return url;
            initial = text; Dialogs.Error(null, "Esa dirección no vale", "Tiene que ser una página web, por ejemplo youtube.com o https://www.netflix.com");
        }
        return null;
    }

    public static IEnumerable<object> AddItems()
    {
        foreach (var (name, url) in WebLinks.Presets.Where(p => !Shown(p.Url))) yield return Make.Item(name, () => Add(url, name));
        yield return new Separator(); yield return Make.Item("Otra web…", () => { if (Ask() is { } u) Add(u, WebLinks.NameOf(u)); }, "\uE710");
    }

    public static void Open(string path) { App.Settings.Usage[path] = App.Settings.Usage.GetValueOrDefault(path) + 1; App.SaveSettings(); StartHome.Run(path); }
    static async Task<ImageSource?> Picture(string path) => System.IO.Directory.Exists(path) ? FolderArt.Image : await Icons.LoadAsync(path, 256);

    public static UIElement Build(WidgetWindow w)
    {
        var s = w.Settings; var icon = new Image(); var name = Make.Text(s.Group, 14, bold: true); name.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { icon, name } };
        var tint = new Border { Margin = new(-16, -14, -16, -14), Opacity = 0.34 }.Res(Border.CornerRadiusProperty, "Radius"); if (s.Plain) tint.Visibility = Visibility.Collapsed;
        // El ratón lo atiende el marco, que distingue arrastrar de pulsar; el botón queda para teclado y lectores de pantalla.
        var link = Make.Button("Abrir " + s.Group, () => Open(s.Url), ""); link.IsHitTestVisible = false; link.Padding = new(0); link.HorizontalContentAlignment = HorizontalAlignment.Center; link.Content = stack; link.ToolTip = null;
        var root = new Grid { Children = { tint, link } };
        void Fit()
        {
            double width = root.ActualWidth, height = root.ActualHeight; if (height < 10) return; bool wide = width > height * 1.7, text = !s.HideNames && (wide || height > 90);
            name.Visibility = text ? Visibility.Visible : Visibility.Collapsed; stack.Orientation = wide ? Orientation.Horizontal : Orientation.Vertical; name.FontSize = Math.Clamp(height * (wide ? 0.27 : 0.12), 12, 30);
            icon.Width = icon.Height = Math.Min(wide ? height * 0.8 : height * (text ? 0.66 : 0.96), width); name.Margin = !text ? new(0) : wide ? new(Math.Clamp(height * 0.22, 10, 28), 0, 0, 0) : new(0, height * 0.06, 0, 0); name.VerticalAlignment = VerticalAlignment.Center; name.MaxWidth = Math.Max(20, wide ? width - icon.Width - name.Margin.Left : width);
        }
        root.SizeChanged += (_, _) => Fit(); w.Restyle = () => { tint.Visibility = s.Plain ? Visibility.Collapsed : Visibility.Visible; Fit(); };
        async void Load() { var i = await Picture(s.Url); icon.Source = i; var c = WebIcons.Tint(i); tint.Background = new LinearGradientBrush(c, Color.FromArgb(40, c.R, c.G, c.B), 35); }
        Load();
        var zoom = new ScaleTransform(); stack.RenderTransformOrigin = new(0.5, 0.5); stack.RenderTransform = zoom;
        void Hover(bool on) { if (!App.Settings.Animations) return; var a = new DoubleAnimation(on ? 1.06 : 1, TimeSpan.FromMilliseconds(140)); zoom.BeginAnimation(ScaleTransform.ScaleXProperty, a); zoom.BeginAnimation(ScaleTransform.ScaleYProperty, a); tint.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 0.55 : 0.34, TimeSpan.FromMilliseconds(140))); }
        System.Windows.Input.MouseEventHandler enter = (_, _) => Hover(true), leave = (_, _) => Hover(false); w.MouseEnter += enter; w.MouseLeave += leave; w.OnClose(() => { w.MouseEnter -= enter; w.MouseLeave -= leave; });
        w.Click = () => Open(s.Url);
        return root;
    }
}
