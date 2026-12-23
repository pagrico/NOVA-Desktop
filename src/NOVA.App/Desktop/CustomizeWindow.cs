using System.Windows;
using System.Windows.Controls;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Todo lo que se puede cambiar de un widget, con el resultado a la vista en el escritorio. Cada espacio guarda lo suyo.</summary>
sealed class CustomizeWindow : NovaWindow
{
    static CustomizeWindow? open;
    protected override string DockId => "nova:settings";

    public static void Show(WidgetSettings s, string name) { open?.Close(); var w = open = new(s, name); w.Closed += (_, _) => { if (open == w) open = null; }; w.Show(); w.Activate(); }

    CustomizeWindow(WidgetSettings s, string name) : base("Personalizar " + name, 540, s.Type is "apps" or "screens" ? 720 : 400)
    {
        Icon = App.IconImage;
        void Live() => App.Widgets.FirstOrDefault(w => w.Settings == s)?.Refresh();
        FrameworkElement Range(string title, string? about, double min, double max, double value, Func<double, string> show, Action<double> set, double step = 1) => SettingsWindow.Range(title, about, min, max, value, show, v => { set(v); Live(); }, step, false);
        FrameworkElement Toggle(string title, string? about, bool value, Action<bool> set) => SettingsWindow.Toggle(title, about, value, v => { set(v); Live(); }, false);
        FrameworkElement Choice<T>(string title, string? about, (string, T)[] options, T value, Action<T> set) => SettingsWindow.Choice(title, about, options, value, v => { set(v); Live(); }, false);
        string Pixels(double v) => $"{v:0} px"; string OrAuto(double v, string unit) => v == 0 ? "Auto" : $"{v:0}{unit}";

        var page = new StackPanel { Margin = new(20, 4, 20, 20) };
        void Section(string title, params FrameworkElement[] rows)
        {
            var t = Make.Text(title, 13, bold: true, dim: true); t.Margin = new(2, page.Children.Count == 0 ? 0 : 12, 0, 8); page.Children.Add(t);
            foreach (var r in rows) { r.Margin = new(0, 0, 0, 8); page.Children.Add(r); }
        }
        if (s.Type == "apps")
        {
            Section("Distribución",
                Range("Aplicaciones por fila", null, 0, 12, s.PerRow, v => OrAuto(v, ""), v => s.PerRow = (int)v),
                Range("Tamaño de los iconos", null, 16, 112, s.IconSize, Pixels, v => s.IconSize = v, 2),
                Range("Separación entre filas", null, 0, 80, s.RowGap, Pixels, v => s.RowGap = v),
                Range("Separación entre columnas", "En Auto se reparten por todo el ancho.", 0, 80, s.ColumnGap, v => OrAuto(v, " px"), v => s.ColumnGap = v),
                Choice("Orden", null, [("A mi gusto, arrastrando", AppOrder.Manual), ("Por nombre", AppOrder.Name), ("Lo más usado primero", AppOrder.MostUsed)], s.Order, v => { s.Order = v; Groups.Save(s.Group); }));
            Section("Textos",
                Toggle("Mostrar el título", "Sin él también se ocultan sus botones. Todo sigue en el clic derecho.", !s.HideTitle, v => s.HideTitle = !v),
                Toggle("Lupa para buscar", "Encuentra una aplicación del grupo escribiendo su nombre. Intro abre la primera.", !s.HideSearch, v => s.HideSearch = !v),
                Toggle("Mostrar los nombres", null, !s.HideNames, v => s.HideNames = !v),
                Range("Tamaño de los nombres", null, 9, 20, s.NameSize, Pixels, v => s.NameSize = v));
        }
        if (s.Type == "web") Section("Textos", Toggle("Mostrar el nombre", null, !s.HideNames, v => s.HideNames = !v));
        if (s.Type == "screens")
        {
            if (Screens.Read() is { Modes.Count: > 0 } r) Section("Modos que se ven", [.. r.Modes.Select(m => Toggle(m.Name, null, !s.Hidden.Contains(m.Id), v => { s.Hidden.Remove(m.Id); if (!v) s.Hidden.Add(m.Id); }))]);
            Section("Textos", Toggle("Mostrar el título", "Si el widget es muy bajo o muy estrecho, se oculta solo.", !s.HideTitle, v => s.HideTitle = !v), Toggle("Mostrar los nombres", "Si no caben, se ocultan solos.", !s.HideNames, v => s.HideNames = !v));
        }
        var ink = Choice("Color del texto", "Automático mira el fondo de escritorio que hay debajo.", [("Automático", TextInk.Auto), ("Claro", TextInk.Light), ("Oscuro", TextInk.Dark)], s.Ink, v => s.Ink = v);
        var glow = Choice("Contorno del texto", "Ayuda cuando el fondo tiene zonas claras y oscuras.", [("Ninguno", TextGlow.None), ("Suave", TextGlow.Soft), ("Fuerte", TextGlow.Strong)], s.Glow, v => s.Glow = v);
        ink.IsEnabled = glow.IsEnabled = s.Plain;
        Section("Fondo", Toggle("Mostrar el fondo", "Sin fondo, el contenido va directamente sobre el escritorio.", !s.Plain, v => { s.Plain = !v; ink.IsEnabled = glow.IsEnabled = s.Plain; }), ink, glow);
        Content = Make.Scroll(page);
    }
}
