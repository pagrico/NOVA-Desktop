using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;

namespace Nova.App.Desktop;

/// <summary>Miniaturas en vivo de las ventanas de una aplicación. Las dibuja Windows (DWM), así que no cuestan CPU a NOVA.</summary>
sealed class PreviewWindow : Window
{
    [StructLayout(LayoutKind.Sequential)] struct THUMB { public uint flags; public RECT dest, source; public byte opacity; public int visible, clientOnly; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int w, h; }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(nint dest, nint source, out nint id);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(nint id);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(nint id, out SIZE s);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(nint id, in THUMB p);

    const double W = 216, H = 132;
    readonly List<nint> thumbs = [];
    readonly DispatcherTimer leave = new() { Interval = TimeSpan.FromMilliseconds(260) };

    /// <param name="at">Punto de anclaje en píxeles; la ventana crece alejándose del borde del dock.</param>
    public PreviewWindow(RunningApp app, Point at, Core.DockEdge edge, Func<bool> overDock)
    {
        // Las miniaturas no se dibujan sobre ventanas transparentes de WPF: esta es opaca, con las esquinas que redondea Windows.
        Title = "NOVA Vista previa"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -10000;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"]; SetResourceReference(BackgroundProperty, "Panel");
        var windows = app.Windows.Take(5).ToList(); var holes = new List<Border>();
        var row = new StackPanel { Orientation = edge is Core.DockEdge.Left or Core.DockEdge.Right ? Orientation.Vertical : Orientation.Horizontal, Margin = new(6) };
        foreach (var h in windows)
        {
            var hole = new Border { Width = W, Height = H, Margin = new(0, 6, 0, 0) }; holes.Add(hole);
            var title = Make.Text(Native.Title(h), 12); title.Width = W - 34;
            var close = Make.Icon("\uE711", "Cerrar ventana", () => { Native.PostMessage(h, 0x10, 0, 0); DockWindow.StayAll(); Close(); }, 10); close.Padding = new(7, 5, 7, 5);
            var tile = Make.Button(Native.Title(h), () => { Close(); WindowTracker.Focus(h); }, ""); tile.Padding = new(8); tile.Content = Make.Column(0, Make.Sides(title, close), hole);
            row.Children.Add(tile);
        }
        Content = row;
        SourceInitialized += (_, _) =>
        {
            var me = new WindowInteropHelper(this).Handle; Native.AddExStyle(me, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Native.Cloak(me, true); int round = 2; Native.DwmSetWindowAttribute(me, 33, ref round, 4);
        };
        ContentRendered += (_, _) =>
        {
            var me = new WindowInteropHelper(this).Handle; Native.SetWindowPos(me, 0, (int)at.X, (int)at.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            UpdateLayout(); Native.GetWindowRect(me, out var r); var screen = System.Windows.Forms.Screen.FromPoint(new((int)at.X, (int)at.Y)).Bounds;
            double x = edge switch { Core.DockEdge.Left => at.X, Core.DockEdge.Right => at.X - r.Width, _ => at.X - r.Width / 2 }, y = edge switch { Core.DockEdge.Top => at.Y, Core.DockEdge.Bottom => at.Y - r.Height, _ => at.Y - r.Height / 2 };
            Native.SetWindowPos(me, 0, (int)Math.Clamp(x, screen.Left + 8, Math.Max(screen.Left + 8, screen.Right - r.Width - 8)), (int)Math.Clamp(y, screen.Top + 8, Math.Max(screen.Top + 8, screen.Bottom - r.Height - 8)), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            for (int i = 0; i < windows.Count; i++)
            {
                if (DwmRegisterThumbnail(me, windows[i], out var id) != 0) continue;
                thumbs.Add(id); DwmQueryThumbnailSourceSize(id, out var s); if (s.w == 0 || s.h == 0) continue;
                var o = holes[i].TranslatePoint(new(), this); double k = Math.Min(W / s.w, H / s.h), w = s.w * k, h = s.h * k, left = (o.X + (W - w) / 2) * dpi, top = (o.Y + (H - h) / 2) * dpi;
                DwmUpdateThumbnailProperties(id, new() { flags = 1 | 4 | 8, dest = new() { Left = (int)left, Top = (int)top, Right = (int)(left + w * dpi), Bottom = (int)(top + h * dpi) }, opacity = 255, visible = 1 });
            }
            Native.Cloak(me, false);
        };
        leave.Tick += (_, _) => { if (!IsMouseOver && !overDock()) Close(); };
        leave.Start();
        Closed += (_, _) => { leave.Stop(); foreach (var t in thumbs) DwmUnregisterThumbnail(t); };
    }
}
