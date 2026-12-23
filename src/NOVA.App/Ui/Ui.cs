using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Nova.App.Ui;

/// <summary>Piezas pequeñas para construir interfaz desde código sin repetir estilos.</summary>
public static class Make
{
    static FontFamily Glyphs => (FontFamily)Application.Current.Resources["Glyphs"];

    public static T Res<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }

    public static TextBlock Text(string text, double size = 13, bool dim = false, bool bold = false, bool wrap = false) =>
        new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }.Res(TextBlock.ForegroundProperty, dim ? "Dim" : "Text");

    public static TextBlock Glyph(string glyph, double size = 15, string brush = "Text") =>
        new TextBlock { Text = glyph, FontFamily = Glyphs, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }.Res(TextBlock.ForegroundProperty, brush);

    public static Button Icon(string glyph, string name, Action click, double size = 15)
    {
        var b = new Button { Content = Glyph(glyph, size), Padding = new(9, 7, 9, 7), ToolTip = name, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    public static Button Button(string text, Action click, string style = "Soft", string? glyph = null)
    {
        object content = text;
        if (glyph is not null)
        {
            var g = Glyph(glyph, 14); g.Margin = new(0, 0, 8, 0);
            var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            if (style == "Primary") { g.Res(TextBlock.ForegroundProperty, "OnAccent"); }
            content = new StackPanel { Orientation = Orientation.Horizontal, Children = { g, t } };
        }
        var b = new Button { Content = content };
        b.SetResourceReference(FrameworkElement.StyleProperty, style.Length == 0 ? typeof(Button) : style);
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    public static StackPanel Row(double gap, params UIElement[] items) => Stack(Orientation.Horizontal, gap, items);
    public static StackPanel Column(double gap, params UIElement[] items) => Stack(Orientation.Vertical, gap, items);
    static StackPanel Stack(Orientation o, double gap, UIElement[] items)
    {
        var s = new StackPanel { Orientation = o };
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0 && items[i] is FrameworkElement f) { var m = f.Margin; f.Margin = o == Orientation.Horizontal ? new(m.Left + gap, m.Top, m.Right, m.Bottom) : new(m.Left, m.Top + gap, m.Right, m.Bottom); }
            s.Children.Add(items[i]);
        }
        return s;
    }

    /// <summary>Contenido a la izquierda que ocupa lo que sobra y acciones a la derecha.</summary>
    public static DockPanel Sides(UIElement left, UIElement right)
    {
        var d = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        d.Children.Add(right); d.Children.Add(left);
        return d;
    }

    public static Border Card(UIElement child, Thickness? padding = null) =>
        new Border { Child = child, Padding = padding ?? new(18, 14, 18, 14), BorderThickness = new(1) }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line").Res(Border.CornerRadiusProperty, "Radius");

    public static ScrollViewer Scroll(UIElement child) => new() { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

    public static Grid Rows(params (GridLength Height, UIElement Child)[] rows)
    {
        var g = new Grid();
        for (int i = 0; i < rows.Length; i++) { g.RowDefinitions.Add(new() { Height = rows[i].Height }); Grid.SetRow(rows[i].Child, i); g.Children.Add(rows[i].Child); }
        return g;
    }
    public static readonly GridLength Auto = GridLength.Auto, Star = new(1, GridUnitType.Star);

    public static MenuItem Item(string header, Action? click = null, string? glyph = null, string gesture = "", bool enabled = true, bool check = false)
    {
        var m = new MenuItem { Header = header, InputGestureText = gesture, IsEnabled = enabled, IsChecked = check };
        if (glyph is not null && !check) m.Icon = Glyph(glyph, 14, "Dim");
        if (click is not null) m.Click += (_, _) => click();
        return m;
    }
    public static MenuItem Sub(string header, string? glyph, params object[] items) { var m = Item(header, null, glyph); foreach (var i in items) m.Items.Add(i); return m; }

    /// <summary>Los null se omiten, así el menú se escribe como una lista con condiciones.</summary>
    public static ContextMenu Menu(params object?[] items)
    {
        var m = new ContextMenu();
        object? last = null;
        foreach (var i in items)
        {
            if (i is null || i is Separator && last is null or Separator) continue;
            m.Items.Add(last = i);
        }
        if (last is Separator) m.Items.Remove(last);
        return m;
    }
    /// <summary>El dock y los widgets no cogen el foco, y sin él Windows no avisa de que se ha pulsado fuera: el menú se quedaría abierto. Mientras hay uno abierto se mira aquí.</summary>
    public static void CloseMenusOutside() => EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) =>
    {
        var m = (ContextMenu)s; var front = Shell.Native.GetForegroundWindow(); Pressed(); // lo pulsado hasta ahora no cuenta
        var t = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        t.Tick += (_, _) => { if (Pressed() || Shell.Native.GetForegroundWindow() != front) m.IsOpen = false; };
        m.Closed += Stop; t.Start();
        void Stop(object? sender, RoutedEventArgs e) { m.Closed -= Stop; t.Stop(); }
    }));

    /// <summary>Si desde la última vez se ha pulsado Esc, o el ratón sobre una ventana que no es de NOVA.</summary>
    static bool Pressed()
    {
        bool esc = Key(0x1B), mouse = Key(1) | Key(2) | Key(4); if (esc || !mouse) return esc;
        Shell.Native.GetCursorPos(out var at); Shell.Native.GetWindowThreadProcessId(Shell.Native.WindowFromPoint(at), out var pid); return pid != Environment.ProcessId;
        static bool Key(int k) => Shell.Native.GetAsyncKeyState(k) != 0; // el bit bajo guarda las pulsaciones cortas entre dos miradas
    }

    public static void OpenBelow(this ContextMenu m, UIElement target) { m.PlacementTarget = target; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.IsOpen = true; }
}

public static class Dialogs
{
    static NovaWindow Window(string title, Window? owner, UIElement body)
    {
        var w = new NovaWindow(title, 460, 100, owner is { IsVisible: true } ? owner : null) { ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height, ShowInTaskbar = owner is null, Topmost = owner is null };
        w.Content = new Border { Child = body, Padding = new(20, 4, 20, 20) };
        return w;
    }

    /// <returns>Índice del botón pulsado, o -1 si se cerró. El último botón es el principal.</returns>
    public static int Ask(Window? owner, string title, string message, params string[] buttons)
    {
        int result = -1;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 22, 0, 0) };
        var text = Make.Text(message, 13.5, wrap: true);
        var w = Window(title, owner, new StackPanel { Children = { text, row } });
        for (int i = 0; i < buttons.Length; i++)
        {
            int n = i;
            var b = Make.Button(buttons[i], () => { result = n; w.Close(); }, i == buttons.Length - 1 ? "Primary" : "Soft");
            b.Margin = new(8, 0, 0, 0); b.IsDefault = i == buttons.Length - 1;
            row.Children.Add(b);
        }
        w.ShowDialog();
        return result;
    }

    public static bool Confirm(Window? owner, string title, string message, string yes) => Ask(owner, title, message, "Cancelar", yes) == 1;
    public static void Error(Window? owner, string title, string message) => Ask(owner, title, message, "Entendido");

    public static string? Prompt(Window? owner, string title, string label, string initial = "", string ok = "Aceptar", bool password = false)
    {
        string? result = null;
        FrameworkElement input; Func<string> read;
        if (password) { var p = new PasswordBox(); input = p; read = () => p.Password; } else { var t = new TextBox { Text = initial }; input = t; read = () => t.Text; }
        AutomationProperties.SetName(input, label);
        input.Margin = new(0, 10, 0, 0);
        NovaWindow? w = null;
        var accept = Make.Button(ok, () => { result = read(); w!.Close(); }, "Primary"); accept.IsDefault = true;
        var cancel = Make.Button("Cancelar", () => w!.Close());
        var row = Make.Row(8, cancel, accept); row.HorizontalAlignment = HorizontalAlignment.Right; row.Margin = new(0, 22, 0, 0);
        w = Window(title, owner, new StackPanel { Children = { Make.Text(label, 13, wrap: true), input, row } });
        w.Loaded += (_, _) => { input.Focus(); if (input is TextBox t) { int dot = t.Text.LastIndexOf('.'); if (dot > 0) t.Select(0, dot); else t.SelectAll(); } };
        w.ShowDialog();
        return string.IsNullOrWhiteSpace(result) ? null : result;
    }

    public static string? PickFolder(string title, string? start = null)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (System.IO.Directory.Exists(start)) d.InitialDirectory = start;
        return d.ShowDialog() == true ? d.FolderName : null;
    }
}
