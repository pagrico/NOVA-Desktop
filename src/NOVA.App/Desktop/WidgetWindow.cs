using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Marco común de los widgets: arrastrar, tamaño y menú. Siempre ocupa casillas enteras de <see cref="WidgetLayout"/>.</summary>
public sealed class WidgetWindow : Window
{
    public WidgetSettings Settings { get; }
    readonly List<Action> cleanup = [];
    readonly WidgetInfo kind;
    readonly Border plate = new();
    static Window? guide;
    /// <summary>Qué hace al pulsarlo sin arrastrar.</summary>
    public Action? Click;
    /// <summary>Cambia el aspecto sin recrear el contenido.</summary>
    public Action? Restyle;
    /// <summary>Abre la búsqueda dentro del widget, si la tiene.</summary>
    public Action? Search;
    /// <summary>Los widgets no cogen el foco al pulsarlos; quien vaya a escribir dentro lo pide.</summary>
    public void TakeKeyboard() => WinKey.BringToFront(Handle);
    public bool HasKeyboard => Native.GetForegroundWindow() == Handle;

    public WidgetWindow(WidgetSettings settings, WidgetInfo kind)
    {
        Settings = settings; this.kind = kind;
        Title = "NOVA " + Caption; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = 0; Width = Height = 100;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; UseLayoutRounding = true; Opacity = 0;
        var grip = new Thumb { Width = 22, Height = 22, Cursor = Cursors.SizeNWSE, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0, ToolTip = "Arrastra para cambiar el tamaño", Template = GripTemplate() };
        Content = new Grid { Children = { plate, grip } };
        Build();
        MouseEnter += (_, _) => grip.Opacity = App.Settings.LockWidgets ? 0 : 0.7; MouseLeave += (_, _) => { if (!grip.IsDragging) grip.Opacity = 0; };
        grip.DragDelta += (_, _) => Pull(); grip.DragCompleted += (_, _) => WidgetLayout.Settle(Settings);
        plate.MouseLeftButtonDown += (_, e) => { if (App.Settings.LockWidgets) Click?.Invoke(); else if (e.ButtonState == MouseButtonState.Pressed) Drag(); };
        PreviewMouseWheel += (_, e) => { if (Keyboard.Modifiers != ModifierKeys.Control) return; int d = e.Delta > 0 ? 1 : -1; Resize(Settings.Cols + d, Settings.Rows + d); e.Handled = true; };
        plate.ContextMenu = new(); plate.ContextMenuOpening += (_, e) => { e.Handled = true; Menu().IsOpen = true; };
        DesktopLayer.Attach(this, kind.Keyboard);
        Loaded += (_, _) => { Place(WidgetLayout.Places(), false); BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(App.Settings.Animations ? 280 : 0))); };
        Theme.Changed += Dress; App.Hub.WallpaperChanged += Dress; Closed += (_, _) => { Clean(); Theme.Changed -= Dress; App.Hub.WallpaperChanged -= Dress; };
    }

    string Caption => Settings.Group.Length > 0 ? Settings.Group : kind.Title;
    void Clean() { foreach (var c in cleanup) c(); cleanup.Clear(); Restyle = null; Search = null; }

    void Build()
    {
        Clean();
        var child = kind.Build(this);
        // Lo fluido aprovecha el espacio con más contenido; lo demás se agranda entero.
        plate.Child = kind.Fluid ? child : new Viewbox { Child = child, Stretch = Stretch.Uniform };
        plate.Padding = new(16, 14, 16, 14); plate.BorderThickness = new(1); plate.Res(Border.CornerRadiusProperty, "Radius"); Dress();
    }

    /// <summary>Aplica al momento un cambio de aspecto, sin volver a crear el contenido si el widget sabe hacerlo.</summary>
    public void Refresh() { if (Restyle is null) Build(); else { Restyle(); Dress(); } }

    bool light = true; int look;
    /// <summary>Fondo del widget o, si no lo lleva, colores de texto que se lean sobre el escritorio.</summary>
    void Dress()
    {
        look++; plate.Child.Effect = null; foreach (var k in Inks) plate.Resources.Remove(k);
        if (!Settings.Plain) { plate.Res(Border.BackgroundProperty, "Glass").Res(Border.BorderBrushProperty, "GlassLine"); return; }
        plate.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); plate.BorderBrush = Brushes.Transparent; // casi invisible: con alfa 0 el ratón la atravesaría
        if (Settings.Ink != TextInk.Auto) { Paint(Settings.Ink == TextInk.Light, null); return; }
        Paint(light, null); _ = Look();
        async Task Look() { int mine = look; if (Handle == 0) return; var l = await Backdrop.LuminanceAsync(spot); if (mine == look && l is { } found) Paint(light = Legibility.LightText(found), found); }
    }

    static readonly string[] Inks = ["Text", "Dim", "Raised", "Line", "Hover", "Accent"];
    void Paint(bool white, double? behind)
    {
        var ink = white ? Colors.White : Color.FromRgb(16, 20, 30); void Set(string key, byte alpha) { var b = new SolidColorBrush(Color.FromArgb(alpha, ink.R, ink.G, ink.B)); b.Freeze(); plate.Resources[key] = b; }
        Set("Text", 255); Set("Dim", 205); Set("Raised", 56); Set("Line", 60); Set("Hover", 44);
        // El color de acento se queda si se distingue del fondo; si no, se usa el del texto.
        var a = ((SolidColorBrush)Application.Current.Resources["Accent"]).Color; if (behind is { } l && Legibility.Contrast(Legibility.Luminance(a.R, a.G, a.B), l) < 2) Set("Accent", 255); else plate.Resources.Remove("Accent");
        plate.Child.Effect = Settings.Glow == TextGlow.None ? null : new DropShadowEffect { Color = white ? Colors.Black : Colors.White, BlurRadius = Settings.Glow == TextGlow.Strong ? 7 : 14, ShadowDepth = Settings.Glow == TextGlow.Strong ? 0 : 1, Opacity = Settings.Glow == TextGlow.Strong ? 1 : 0.55 };
    }

    static ControlTemplate GripTemplate()
    {
        var hit = new FrameworkElementFactory(typeof(Border)); hit.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));
        var arc = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path)); arc.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 15,5 A 10,10 0 0 1 5,15"));
        arc.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 2.5); arc.SetValue(System.Windows.Shapes.Shape.StrokeStartLineCapProperty, PenLineCap.Round); arc.SetValue(System.Windows.Shapes.Shape.StrokeEndLineCapProperty, PenLineCap.Round); arc.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
        hit.AppendChild(arc); return new(typeof(Thumb)) { VisualTree = hit };
    }

    // ---------- Menú ----------

    ContextMenu Menu()
    {
        void Change(Action a) { a(); App.SaveSettings(); Build(); }
        void Times(double k) => Resize((int)Math.Round(kind.Cols * k), (int)Math.Round(kind.Rows * k));
        var m = Make.Menu(
            Make.Sub("Tamaño", "\uE740", Make.Item("Pequeño", () => Times(0.7)), Make.Item("Normal", () => Times(1)), Make.Item("Grande", () => Times(1.4)), Make.Item("Enorme", () => Times(2)), new Separator(), Make.Item("También: esquina inferior derecha", enabled: false), Make.Item("O Ctrl y la rueda del ratón", enabled: false)),
            Make.Item("Personalizar…", () => CustomizeWindow.Show(Settings, Caption), "\uE9E9"), Make.Item("Sin fondo", () => Change(() => Settings.Plain ^= true), check: Settings.Plain), new Separator(),
            Make.Sub("Ordenar los widgets", "\uE8CB", Make.Item("En columna a la derecha", () => WidgetLayout.Arrange(WidgetSide.Right)), Make.Item("En columna a la izquierda", () => WidgetLayout.Arrange(WidgetSide.Left)), Make.Item("En fila arriba", () => WidgetLayout.Arrange(WidgetSide.Top))),
            Make.Sub("Añadir", "\uE710", [.. Widgets.AddItems()]),
            Make.Item("Bloquear posición y tamaño", () => { App.Settings.LockWidgets ^= true; App.SaveSettings(); }, check: App.Settings.LockWidgets),
            Make.Item("Ajustes de widgets…", () => App.ShowSettings("Widgets"), "\uE713"), Make.Item($"Quitar {Caption}", () => { Settings.Enabled = false; App.SaveSettings(); App.ApplyDesktop(); }, "\uE711"));
        if (kind.Type == "clock")
        {
            m.Items.Insert(1, Make.Item("Mostrar segundos", () => Change(() => Settings.Seconds ^= true), check: Settings.Seconds));
            m.Items.Insert(1, Make.Sub("Estilo del reloj", "\uE790", [.. Widgets.ClockStyles.Select(s => Make.Item(s.Title, () => Change(() => Settings.Style = s.Id), check: Settings.Style == s.Id))]));
        }
        if (kind.Type == "web")
        {
            m.Items.Insert(0, Make.Item("Abrir", () => Click?.Invoke(), "\uE8A7"));
            m.Items.Insert(1, WebLinks.IsWeb(Settings.Url) ? Make.Item("Cambiar dirección…", () => { if (Cards.Ask(Settings.Url) is { } u) Change(() => { if (Settings.Group == WebLinks.NameOf(Settings.Url)) Settings.Group = WebLinks.NameOf(u); Settings.Url = u; }); }, "\uE71B")
                : Make.Item("Ejecutar como administrador", () => Files.Launch.Open(Settings.Url, verb: "runas"), "\uE7EF"));
            m.Items.Insert(2, Make.Item("Cambiar nombre…", () => { if (Dialogs.Prompt(null, "Cambiar nombre", "Nombre:", Settings.Group)?.Trim() is { Length: > 0 } n) Change(() => Settings.Group = n); }, "\uE8AC"));
            m.Items.Insert(3, Make.Item("Mostrar el nombre", () => Change(() => Settings.HideNames ^= true), check: !Settings.HideNames)); m.Items.Insert(4, new Separator());
        }
        if (kind.Type == "screens" && Screens.Exe is not null)
        {
            m.Items.Insert(0, Make.Item("Siguiente modo", Screens.Next, "\uE8AB")); m.Items.Insert(1, Make.Item("Abrir Lanzadera", Screens.Open, "\uE8A7")); m.Items.Insert(2, new Separator());
        }
        if (kind.Type == "apps")
        {
            int at = 0; if (!Settings.HideSearch) m.Items.Insert(at++, Make.Item("Buscar…", () => Search?.Invoke(), "\uE721")); m.Items.Insert(at++, Make.Item("Elegir aplicaciones…", () => new AppPicker(Settings.Group).Show(), "\uE710"));
            m.Items.Insert(at, new Separator());
        }
        return m;
    }

    // ---------- Sitio y tamaño ----------

    nint Handle => new WindowInteropHelper(this).Handle;
    System.Drawing.Rectangle Bounds() { Native.GetWindowRect(Handle, out var r); return new(r.Left, r.Top, r.Width, r.Height); }
    static void Put(nint h, System.Drawing.Rectangle r) => Native.SetWindowPos(h, 0, r.X, r.Y, r.Width, r.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    int run; System.Drawing.Rectangle spot;

    /// <summary>Lleva la ventana a sus casillas; si ya se ve, deslizándose. Sin sitio en esta pantalla, no se enseña.</summary>
    /// <param name="places">Lo que devuelve <see cref="WidgetLayout.Places"/>.</param>
    internal async void Place(Dictionary<WidgetSettings, (System.Drawing.Rectangle Bounds, double Zoom)> places, bool animate)
    {
        int mine = ++run; if (!places.TryGetValue(Settings, out var place)) { Visibility = Visibility.Hidden; return; }
        Visibility = Visibility.Visible; var body = (FrameworkElement)Content; if ((body.LayoutTransform as ScaleTransform)?.ScaleX is not { } k0 ? place.Zoom != 1 : k0 != place.Zoom) body.LayoutTransform = new ScaleTransform(place.Zoom, place.Zoom);
        var to = spot = place.Bounds; var from = Bounds(); if (from == to) return;
        if (Settings.Plain && Settings.Ink == TextInk.Auto) Dress(); // en el sitio nuevo el fondo puede ser otro
        if (animate && App.Settings.Animations && IsLoaded)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 180)
            {
                double k = 1 - Math.Pow(1 - clock.ElapsedMilliseconds / 180.0, 3); int L(int a, int b) => (int)(a + (b - a) * k);
                Put(Handle, new(L(from.X, to.X), L(from.Y, to.Y), L(from.Width, to.Width), L(from.Height, to.Height)));
                await Dispatcher.Yield(DispatcherPriority.Background); await Task.Delay(8); if (mine != run || Handle == 0) return;
            }
        }
        Native.MoveToMonitor(Handle, to); Put(Handle, to); if (Bounds() != to) Put(Handle, to); // al entrar en un monitor con otra escala, Windows le cambia el tamaño por su cuenta
    }

    void Drag()
    {
        run++; var before = (Settings.Screen, Settings.Col, Settings.Row, Settings.Cols, Settings.Rows); var start = Bounds();
        void Show(object? s, EventArgs e) { WidgetLayout.MoveTo(Settings, Bounds()); Guide(WidgetLayout.Pixels(Settings)); }
        LocationChanged += Show;
        try { DragMove(); } finally { LocationChanged -= Show; guide?.Hide(); }
        var end = Bounds(); if (Math.Abs(end.X - start.X) + Math.Abs(end.Y - start.Y) > (Click is null ? 0 : 6)) { WidgetLayout.Settle(Settings); return; }
        (Settings.Screen, Settings.Col, Settings.Row, Settings.Cols, Settings.Rows) = before; Put(Handle, start); Click?.Invoke(); // el pulso mueve algún píxel: sigue siendo un clic
    }

    /// <summary>Marca dónde va a quedar el widget mientras se arrastra.</summary>
    void Guide(System.Drawing.Rectangle r)
    {
        if (guide is null)
        {
            guide = new() { Title = "NOVA Guía", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, IsHitTestVisible = false, Left = 0, Top = 0, Width = 10, Height = 10, Content = new Border { BorderThickness = new(2), Opacity = 0.9 }.Res(Border.BackgroundProperty, "AccentSoft").Res(Border.BorderBrushProperty, "Accent").Res(Border.CornerRadiusProperty, "Radius") };
            guide.SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(guide).Handle, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x20); // el ratón la atraviesa
        }
        var h = new WindowInteropHelper(guide).EnsureHandle(); Put(h, r); if (!guide.IsVisible) guide.Show();
        Native.SetWindowPos(h, Handle, r.X, r.Y, r.Width, r.Height, Native.SWP_NOACTIVATE); // justo debajo del widget
    }

    void Pull()
    {
        Native.GetCursorPos(out var p); var b = Bounds(); var (cols, rows) = WidgetLayout.Size(Settings, p.X - b.Left, p.Y - b.Top);
        if (WidgetLayout.Resize(Settings, cols, rows)) Put(Handle, spot = WidgetLayout.Pixels(Settings));
    }

    void Resize(int cols, int rows) { if (!App.Settings.LockWidgets && WidgetLayout.Resize(Settings, cols, rows)) WidgetLayout.Settle(Settings); }

    // ---------- Servicios para cada widget: se apagan solos al cerrarlo ----------

    public void Every(TimeSpan interval, Action action)
    {
        action();
        var t = new DispatcherTimer(interval, DispatcherPriority.Background, (_, _) => action(), Dispatcher);
        cleanup.Add(t.Stop);
    }
    public void OnClose(Action action) => cleanup.Add(action);
}

/// <param name="Cols">Tamaño normal, en casillas.</param>
/// <param name="Fluid">true si al agrandarlo cabe más contenido; false si el contenido crece.</param>
public sealed record WidgetInfo(string Type, string Title, string Glyph, int Cols, int Rows, bool Fluid, bool Keyboard, Func<WidgetWindow, UIElement> Build);
