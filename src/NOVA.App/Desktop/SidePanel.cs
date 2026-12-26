using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;
using Panel = System.Windows.Controls.Panel;

namespace Nova.App.Desktop;

/// <summary>Panel que sale en la esquina inferior derecha y se cierra al pulsar fuera: el centro de control y las notificaciones.</summary>
abstract class SidePanel : Window
{
    protected readonly StackPanel content = new() { Margin = new(16, 14, 16, 16) };
    readonly ScrollViewer scroll; readonly Border plate;

    protected SidePanel(string title)
    {
        Title = title; Width = 428; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true; Focusable = true; FocusVisualStyle = null;
        WindowStartupLocation = WindowStartupLocation.Manual; FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        scroll = Make.Scroll(content);
        plate = new Border { Margin = new(24), VerticalAlignment = VerticalAlignment.Bottom, BorderThickness = new(1), CornerRadius = new(18), Child = scroll, Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.45 } }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line");
        Content = plate;
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW);
        Native.NoUserClose(this, Dismiss); Deactivated += (_, _) => Dismiss();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; } };
        // Si una sección cambia con el panel abierto, la altura se ajusta poco a poco en vez de saltar.
        content.SizeChanged += (_, e) =>
        {
            if (!IsVisible || closing || !App.Settings.Animations || e.PreviousSize.Height == 0 || Math.Abs(e.NewSize.Height - e.PreviousSize.Height) < 1) return;
            double extra = content.Margin.Top + content.Margin.Bottom; var a = new DoubleAnimation(Math.Min(scroll.MaxHeight, scroll.ActualHeight), Math.Min(scroll.MaxHeight, e.NewSize.Height + extra), TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden; a.Completed += (_, _) => scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; scroll.BeginAnimation(HeightProperty, a);
        };
    }

    public abstract void Refresh();

    /// <summary>Alto que ocupa el dock cuando está abajo.</summary>
    public static double DockSpace => App.Settings.Look.Dock is { Enabled: true, Edge: DockEdge.Bottom } d ? d.IconSize + 34 + d.Margin : 12;

    System.Drawing.Rectangle screen; bool closing;
    void Dismiss() { if (!IsVisible || closing) return; closing = true; Reveal.Close(this, plate, () => closing); }

    public void Toggle()
    {
        if (IsVisible && !closing) { Dismiss(); return; }
        closing = false;
        screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var h = new WindowInteropHelper(this).EnsureHandle(); Native.Cloak(h, true);
        scroll.ScrollToTop(); Refresh(); Show(); Place(h); WinKey.BringToFront(h);
        Reveal.Open(this, plate, 26); Focus();
    }

    /// <summary>La ventana ocupa siempre todo el alto y el panel crece dentro desde abajo: así no se mueve al llegar cada sección. Lo transparente deja pasar los clics.</summary>
    void Place(nint h)
    {
        Native.MoveToMonitor(h, screen);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, space = DockSpace;
        double height = Math.Max(260, screen.Height / dpi + 24 - space); scroll.MaxHeight = height - 60;
        Native.SetWindowPos(h, 0, screen.Right - (int)((ActualWidth - 10) * dpi), screen.Bottom - (int)((height - 24 + space) * dpi), (int)(Width * dpi), (int)(height * dpi), Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    protected void Go(Action run) { Dismiss(); run(); }

    /// <summary>Si un controlador falla, su sección se queda como estaba y el resto del panel sigue funcionando.</summary>
    protected static async Task Section(Func<Task> build) { try { await build(); } catch (Exception ex) { Log.Error("Panel lateral", ex); } }

    /// <summary>Cambia el contenido de golpe, y solo si los datos son otros: es lo que evita los parpadeos.</summary>
    /// <param name="key">Resumen de los datos mostrados.</param>
    protected static void Fill(Panel host, string key, Func<IEnumerable<UIElement>> build)
    {
        if (host.Tag as string == key || host.IsMouseCaptureWithin) return; // no se quita un deslizador mientras se arrastra
        var items = build().ToList(); host.Children.Clear(); foreach (var i in items) host.Children.Add(i); host.Tag = key;
        if (host.Parent is Border card) card.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
