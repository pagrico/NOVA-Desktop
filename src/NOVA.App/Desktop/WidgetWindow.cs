using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Marco común de los widgets: arrastrar, tamaño, menú y posición. Vive pegado al escritorio, por debajo de las ventanas.</summary>
public sealed class WidgetWindow : Window
{
    public WidgetSettings Settings { get; }
    readonly List<Action> cleanup = [];
    readonly ScaleTransform scale = new();
    readonly WidgetInfo kind;

    public WidgetWindow(WidgetSettings settings, WidgetInfo kind)
    {
        Settings = settings; this.kind = kind;
        Title = "NOVA " + kind.Title; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; UseLayoutRounding = true;
        var plate = new Border { Width = kind.Width, Padding = new(18, 16, 18, 16), BorderThickness = new(1), LayoutTransform = scale, Child = kind.Build(this) }
            .Res(Border.BackgroundProperty, "Glass").Res(Border.BorderBrushProperty, "GlassLine").Res(Border.CornerRadiusProperty, "Radius");
        Content = plate;
        scale.ScaleX = scale.ScaleY = Math.Clamp(settings.Scale, 0.6, 2.5);
        plate.MouseLeftButtonDown += (_, e) => { if (App.Settings.LockWidgets || e.ButtonState != MouseButtonState.Pressed) return; DragMove(); SnapAndSave(); };
        plate.MouseWheel += (_, e) => { if (Keyboard.Modifiers == ModifierKeys.Control) { Resize(e.Delta > 0 ? 0.05 : -0.05); e.Handled = true; } };
        plate.ContextMenuOpening += (_, e) => { e.Handled = true; Menu().IsOpen = true; };
        plate.ContextMenu = new();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | (kind.Keyboard ? 0 : Native.WS_EX_NOACTIVATE));
            if (!kind.Keyboard) HwndSource.FromHwnd(h)!.AddHook((nint _, int msg, nint _, nint _, ref bool handled) => { if (msg != Native.WM_MOUSEACTIVATE) return 0; handled = true; return 3; });
        };
        Loaded += (_, _) => { PlaceInside(); Layer(); };
        Deactivated += (_, _) => Layer();
        App.Hub.ForegroundChanged += Layer;
        Closed += (_, _) => { App.Hub.ForegroundChanged -= Layer; foreach (var c in cleanup) c(); };
    }

    ContextMenu Menu() => Make.Menu(
        Make.Item("Más grande", () => Resize(0.1), "\uE8A3", "Ctrl+rueda"), Make.Item("Más pequeño", () => Resize(-0.1), "\uE71F"), Make.Item("Tamaño original", () => Resize(1 - Settings.Scale), "\uE740"), new Separator(),
        Make.Item("Bloquear posición", () => { App.Settings.LockWidgets ^= true; App.SaveSettings(); }, check: App.Settings.LockWidgets),
        Make.Item("Ajustes de widgets…", () => App.ShowSettings("Widgets"), "\uE713"), Make.Item($"Quitar {kind.Title.ToLowerInvariant()}", () => { Settings.Enabled = false; App.SaveSettings(); App.ApplyDesktop(); }, "\uE711"));

    void Resize(double delta) { Settings.Scale = Math.Round(Math.Clamp(Settings.Scale + delta, 0.6, 2.5), 2); scale.ScaleX = scale.ScaleY = Settings.Scale; App.SaveSettings(); }

    void SnapAndSave()
    {
        const double grid = 10;
        Left = Math.Round(Left / grid) * grid; Top = Math.Round(Top / grid) * grid;
        Settings.X = Left; Settings.Y = Top;
        App.SaveSettings();
    }

    /// <summary>Si el monitor donde estaba ya no existe, vuelve a un sitio visible.</summary>
    void PlaceInside()
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (double.IsNaN(Settings.X) || double.IsNaN(Settings.Y) || !screen.Contains(new Point(Settings.X + 30, Settings.Y + 30))) { var w = SystemParameters.WorkArea; Settings.X = w.Right - ActualWidth - 30; Settings.Y = w.Top + 30; }
        Left = Settings.X; Top = Settings.Y;
    }

    /// <summary>Con el escritorio delante (Win+D) los widgets se ven; en cuanto hay otra ventana, quedan debajo de ella.</summary>
    void Layer()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == 0 || IsActive) return;
        bool desktop = Native.ClassName(Native.GetForegroundWindow()) is "Progman" or "WorkerW";
        Native.SetWindowPos(h, desktop ? -1 : 1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    // ---------- Servicios para cada widget: se apagan solos al cerrarlo ----------

    public void Every(TimeSpan interval, Action action)
    {
        action();
        var t = new DispatcherTimer(interval, DispatcherPriority.Background, (_, _) => action(), Dispatcher);
        cleanup.Add(t.Stop);
    }
    public void OnClose(Action action) => cleanup.Add(action);
}

public sealed record WidgetInfo(string Type, string Title, string Glyph, double Width, bool Keyboard, Func<WidgetWindow, UIElement> Build);
