using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Arrange;

/// <summary>Un diseño en pequeño.</summary>
static class LayoutArt
{
    /// <param name="pick">Si no es null, cada zona es un botón.</param>
    public static Canvas Draw(WindowLayout layout, double width, double height, Action<int>? pick = null)
    {
        var c = new Canvas { Width = width, Height = height };
        for (int i = 0; i < layout.Zones.Count; i++)
        {
            var r = layout.Zones[i].In(new(0, 0, (int)width, (int)height), 3); int n = i; FrameworkElement e;
            if (pick is null) e = new Border { CornerRadius = new(4) }.Res(Border.BackgroundProperty, "Raised");
            else { var b = Make.Button($"{layout.Name}, zona {i + 1}", () => pick(n)); b.Padding = default; b.Content = Make.Text($"{i + 1}", 12, dim: true); b.ToolTip = $"Zona {i + 1}"; e = b; }
            e.Width = r.Width; e.Height = r.Height; Canvas.SetLeft(e, r.Left); Canvas.SetTop(e, r.Top); c.Children.Add(e);
        }
        return c;
    }
}

/// <summary>Las zonas del monitor mientras se arrastra una ventana con Mayús. Los clics la atraviesan y no quita el foco.</summary>
sealed class ZoneOverlay : Window
{
    static ZoneOverlay? open; static DispatcherTimer? timer; static nint dragged; static (Display Screen, int Zone)? target;

    /// <summary>Empieza a seguir una ventana que el usuario está moviendo; las zonas salen al pulsar Mayús.</summary>
    public static void Track(nint window)
    {
        Native.GetCursorPos(out var p);
        if (Native.SendMessageTimeout(window, 0x84, 0, (nint)((p.Y & 0xFFFF) << 16 | p.X & 0xFFFF), 2, 100, out var hit) == 0 || hit is >= 10 and <= 17) return; // WM_NCHITTEST: tira de un borde, cambia de tamaño
        dragged = window; timer ??= Clock(); timer.Start();
        static DispatcherTimer Clock() { var t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) }; t.Tick += (_, _) => Follow(); return t; }
    }

    static void Follow()
    {
        if ((Native.GetAsyncKeyState(0x10) & 0x8000) == 0) { open?.Close(); open = null; target = null; return; }
        Native.GetCursorPos(out var p); var d = Displays.At(new(p.X, p.Y));
        if (open?.screen.Device != d.Device) { open?.Close(); open = new(d); open.Show(); }
        int zone = open.At(p.X, p.Y); if (target?.Zone != zone || target?.Screen != d) open.Mark(zone);
        target = zone < 0 ? null : (d, zone);
    }

    /// <summary>El usuario ha soltado la ventana.</summary>
    public static void Release()
    {
        if (dragged == 0) return;
        var (h, to) = (dragged, target); timer?.Stop(); open?.Close(); open = null; dragged = 0; target = null;
        if (to is { } t) _ = WindowManager.PlaceAsync(h, t.Screen, App.Settings.Windows.For(t.Screen.Key), t.Zone);
    }

    readonly Display screen; readonly List<(System.Drawing.Rectangle Area, Border Box)> zones = [];

    ZoneOverlay(Display d)
    {
        screen = d; Title = "NOVA Zonas"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual; FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; var canvas = new Canvas(); Content = canvas;
        foreach (var (z, i) in App.Settings.Windows.For(d.Key).Zones.Select((z, i) => (z, i)))
        {
            var r = WindowManager.Pixels(d, z);
            var box = new Border { Width = r.Width / d.Dpi, Height = r.Height / d.Dpi, BorderThickness = new(2), Child = Make.Text($"{i + 1}", 40, bold: true) }.Res(Border.CornerRadiusProperty, "Radius").Res(Border.BorderBrushProperty, "Accent");
            ((TextBlock)box.Child).HorizontalAlignment = HorizontalAlignment.Center; Canvas.SetLeft(box, (r.Left - d.Bounds.Left) / d.Dpi); Canvas.SetTop(box, (r.Top - d.Bounds.Top) / d.Dpi); canvas.Children.Add(box); zones.Add((r, box));
        }
        Mark(-1);
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle; Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x20);
            Native.MoveToMonitor(h, d.Bounds); Native.SetWindowPos(h, 0, d.Bounds.Left, d.Bounds.Top, d.Bounds.Width, d.Bounds.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        };
    }

    int At(int x, int y) => zones.FindIndex(z => z.Area.Contains(x, y));
    void Mark(int zone) { for (int i = 0; i < zones.Count; i++) { zones[i].Box.Res(Border.BackgroundProperty, i == zone ? "Accent" : "DockGlass"); zones[i].Box.Opacity = i == zone ? 0.75 : 0.6; } }
}

/// <summary>Elegir con un atajo dónde va la ventana que se está usando.</summary>
sealed class LayoutPicker : Window
{
    static LayoutPicker? open;
    public static void Toggle()
    {
        if (open is not null) { open.Close(); return; }
        var h = Native.GetForegroundWindow(); if (!WindowTracker.IsAppWindow(h)) h = WindowManager.Visible().FirstOrDefault();
        if (h == 0) { Modules.Find("nova:windows")!.Open(); return; }
        open = new(h); open.Closed += (_, _) => open = null; open.Open();
    }

    readonly nint window; Display screen; readonly WrapPanel cards = new() { MaxWidth = 740 }; readonly StackPanel monitors = new() { Orientation = Orientation.Horizontal }; bool closing;

    LayoutPicker(nint h)
    {
        window = h; screen = WindowManager.ScreenOf(h);
        Title = "NOVA Diseños"; SizeToContent = SizeToContent.WidthAndHeight; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -10000; FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        var title = Make.Text(Native.Title(h), 15, bold: true); title.MaxWidth = 420; title.HorizontalAlignment = HorizontalAlignment.Left;
        var hint = Make.Text("Pulsa una zona, o su número, para poner ahí la ventana. «Repartir» coloca todas las que se ven.", 12, dim: true);
        var head = Make.Sides(Make.Column(3, title, hint), monitors); head.Margin = new(6, 0, 6, 12);
        var foot = Make.Row(6, Make.Button("Deshacer lo último", () => { Close(); _ = WindowManager.UndoAsync(); }, "", "\uE7A7"), Make.Button("Diseños y perfiles…", () => { Close(); Modules.Find("nova:windows")!.Open(); }, "", "\uE737")); foot.Children[0].IsEnabled = WindowManager.CanUndo; foot.Margin = new(0, 8, 0, 0);
        Content = new Border { Margin = new(24), Padding = new(18), BorderThickness = new(1), CornerRadius = new(18), Child = Make.Column(0, head, cards, foot), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.45 } }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line");
        KeyboardNavigation.SetDirectionalNavigation(cards, KeyboardNavigationMode.Contained);
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW);
        Closing += (_, _) => closing = true; Deactivated += (_, _) => { if (!closing) Close(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
            int n = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1; if (n < 0) return;
            var card = cards.Children.OfType<FrameworkElement>().FirstOrDefault(c => c.IsKeyboardFocusWithin) ?? (FrameworkElement)cards.Children[0];
            if (card.Tag is WindowLayout l && n < l.Zones.Count) { e.Handled = true; Pick(l, n); }
        };
        Draw();
    }

    void Draw()
    {
        monitors.Children.Clear(); var all = Displays.All;
        if (all.Count > 1) for (int i = 0; i < all.Count; i++) { var d = all[i]; monitors.Children.Add(Make.Button($"Monitor {i + 1}", () => { screen = d; Draw(); }, d.Device == screen.Device ? "Soft" : "")); }
        cards.Children.Clear(); double height = 150.0 * screen.Bounds.Height / screen.Bounds.Width; if (height > 170) height = 170; double width = height * screen.Bounds.Width / screen.Bounds.Height;
        var now = App.Settings.Windows.For(screen.Key);
        foreach (var l in App.Settings.Windows.All.OrderByDescending(l => l == now)) // el que ya se usa en este monitor, el primero
        {
            var all1 = Make.Button("Repartir", () => { Close(); _ = WindowManager.ArrangeAsync(screen, l, window); }, ""); all1.Padding = new(6, 3, 6, 3); all1.FontSize = 12; AutomationProperties.SetName(all1, "Repartir en " + l.Name);
            var name = Make.Text(l.Name, 12, bold: l == now); name.Margin = new(4, 0, 4, 0); var foot = Make.Sides(name, all1); foot.Width = Math.Max(172, width); foot.Margin = new(0, 4, 0, 0);
            var art = LayoutArt.Draw(l, width, height, n => Pick(l, n)); cards.Children.Add(new Border { Tag = l, Margin = new(6), Child = new StackPanel { Children = { art, foot } } });
        }
    }

    void Pick(WindowLayout l, int zone) { Close(); _ = WindowManager.PlaceAsync(window, screen, l, zone); }

    void Open()
    {
        var h = new WindowInteropHelper(this).EnsureHandle(); Native.Cloak(h, true); Show(); Native.MoveToMonitor(h, screen.WorkingArea); UpdateLayout(); Native.GetWindowRect(h, out var r); var a = screen.WorkingArea;
        Native.SetWindowPos(h, 0, a.Left + (a.Width - r.Width) / 2, a.Top + (a.Height - r.Height) / 2, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER);
        Reveal.Open(this, (FrameworkElement)Content, -14); WinKey.BringToFront(h); ((Panel)((StackPanel)((Border)cards.Children[0]).Child).Children[0]).Children[0].Focus();
    }
}
