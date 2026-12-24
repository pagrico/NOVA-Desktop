using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Nova.App.Shell;
using Nova.App.Ui;
using Windows.Media.Playback;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using MediaPlayer = Windows.Media.Playback.MediaPlayer;

namespace Nova.App.Media;

/// <summary>El vídeo. Es una ventana hija que dibuja la gráfica, y WPF no puede pintar encima: los subtítulos y los mandos a pantalla completa van en otra ventana transparente, <see cref="VideoOverlay"/>.</summary>
sealed class VideoView : HwndHost
{
    HwndSource? host; Compositor? compositor; DesktopWindowTarget? target; MediaPlayer? player; MediaPlayerSurface? surface; SpriteVisual? visual; CompositionSurfaceBrush? brush; bool hidden;
    public event Action? Moved, Clicked, DoubleClicked, RightClicked; public event Action<int>? Wheel;
    /// <summary>Se quita solo a pantalla completa, cuando el ratón lleva un rato quieto.</summary>
    public bool HideCursor { get => hidden; set { if (hidden != value) { hidden = value; if (host is not null && IsMouseIn) SetCursor(value ? 0 : LoadCursor(0, 32512)); } } }
    bool IsMouseIn { get { GetCursorPos(out var p); return Native.GetWindowRect(Handle, out var r) && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom; } }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        host = new(new HwndSourceParameters("NOVA Vídeo") { ParentWindow = parent.Handle, Width = 1, Height = 1, WindowClassStyle = 0x8, WindowStyle = 0x40000000 | 0x10000000 | 0x04000000, ExtendedWindowStyle = 0x200000 });
        host.AddHook(Hook); compositor = Composition.Create(); target = Composition.Target(compositor, host.Handle);
        var root = compositor.CreateSpriteVisual(); root.RelativeSizeAdjustment = new(1); root.Brush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0)); target.Root = root; visual = compositor.CreateSpriteVisual(); root.Children.InsertAtTop(visual); Attach();
        return new(this, host.Handle);
    }
    /// <summary>Coge la imagen del reproductor que haya ahora.</summary>
    public void Attach()
    {
        if (compositor is null || visual is null || player == Player.Engine) return; Detach(); player = Player.Engine; surface = player.GetSurface(compositor); brush = compositor.CreateSurfaceBrush(surface.CompositionSurface); brush.Stretch = CompositionStretch.Fill; visual.Brush = brush;
        player.PlaybackSession.NaturalVideoSizeChanged += Sized; Fit();
    }
    void Sized(MediaPlaybackSession s, object _) => Dispatcher.BeginInvoke(Fit);
    void Detach()
    {
        if (player is not null) try { player.PlaybackSession.NaturalVideoSizeChanged -= Sized; } catch (Exception ex) when (ex is ObjectDisposedException or COMException) { } // ya se había cerrado
        if (visual is not null) visual.Brush = null; brush?.Dispose(); surface?.Dispose(); (brush, surface, player) = (null, null, null);
    }
    /// <summary>La imagen entera, centrada y a los píxeles justos.</summary>
    void Fit()
    {
        if (player is null || visual is null || host is null || !Native.GetWindowRect(host.Handle, out var r)) return; double w = player.PlaybackSession.NaturalVideoWidth, h = player.PlaybackSession.NaturalVideoHeight; if (w < 1 || h < 1 || r.Width < 1 || r.Height < 1) return;
        double k = Math.Min(r.Width / w, r.Height / h); int fw = Math.Max(1, (int)Math.Round(w * k)), fh = Math.Max(1, (int)Math.Round(h * k)); player.SetSurfaceSize(new(fw, fh)); visual.Size = new(fw, fh); visual.Offset = new((r.Width - fw) / 2, (r.Height - fh) / 2, 0);
    }
    protected override void OnWindowPositionChanged(Rect r) { base.OnWindowPositionChanged(r); Fit(); }

    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        switch (msg)
        {
            case 0x20 when hidden: SetCursor(0); handled = true; return 1;
            case 0x200: if (l != last) { last = l; Moved?.Invoke(); } break; // Windows repite el aviso aunque no se mueva
            case 0x201: Clicked?.Invoke(); handled = true; break;
            case 0x203: DoubleClicked?.Invoke(); handled = true; break;
            case 0x205: RightClicked?.Invoke(); handled = true; break;
            case 0x20A: Wheel?.Invoke((short)(w >> 16)); handled = true; break;
        }
        return 0;
    }
    nint last;
    protected override void DestroyWindowCore(HandleRef h) { HideCursor = false; Detach(); target?.Dispose(); compositor?.Dispose(); host?.Dispose(); (target, compositor, host, visual) = (null, null, null, null); }

    struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern nint SetCursor(nint c);
    [DllImport("user32.dll")] static extern nint LoadCursor(nint instance, nint id);
}

/// <summary>Una franja transparente sobre la parte de abajo del vídeo, con los subtítulos y, a pantalla completa, los mandos. Lo transparente deja pasar el ratón y nunca coge el foco.</summary>
sealed class VideoOverlay : Window
{
    readonly VideoView video; readonly TextBlock text = new() { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(40, 0, 40, 18), Effect = new DropShadowEffect { BlurRadius = 7, ShadowDepth = 0, Opacity = 1, Color = Colors.Black } };
    readonly Border bar; readonly DispatcherTimer idle; bool full;

    public VideoOverlay(Window owner, VideoView video, UIElement controls)
    {
        this.video = video; Owner = owner; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Focusable = false; ResizeMode = ResizeMode.NoResize; Title = "NOVA Subtítulos";
        bar = new Border { Child = controls, CornerRadius = new(14), Margin = new(24, 0, 24, 20), Padding = new(8, 4, 8, 4), Visibility = Visibility.Collapsed, MaxWidth = 1300 }; bar.Res(Border.BackgroundProperty, "Panel");
        Content = new DockPanel { LastChildFill = false, Children = { bar, text } }; DockPanel.SetDock(bar, Dock.Bottom); DockPanel.SetDock(text, Dock.Bottom);
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_NOACTIVATE | 0x80);
        idle = new(TimeSpan.FromSeconds(2.5), DispatcherPriority.Background, (_, _) => { if (!full || bar.IsMouseOver || !Player.Playing || bar.ContextMenu is { IsOpen: true }) return; bar.Visibility = Visibility.Collapsed; video.HideCursor = true; idle!.Stop(); }, Dispatcher); idle.Stop();
        video.Moved += Wake; Player.Subtitle += Say; owner.LocationChanged += Moved; owner.StateChanged += Moved; video.SizeChanged += Moved;
        Closed += (_, _) => { idle.Stop(); video.Moved -= Wake; Player.Subtitle -= Say; owner.LocationChanged -= Moved; owner.StateChanged -= Moved; video.SizeChanged -= Moved; };
    }
    void Say(string t) { text.Text = t; text.FontSize = App.Settings.Media.SubtitleSize * (full ? 1.35 : 1); }
    public bool Full { set { full = value; Say(text.Text); if (value) Wake(); else { idle.Stop(); bar.Visibility = Visibility.Collapsed; video.HideCursor = false; } Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded); } }
    /// <summary>Enseña los mandos hasta que el ratón vuelva a estar quieto.</summary>
    public void Wake() { if (!full) return; video.HideCursor = false; bar.Visibility = Visibility.Visible; idle.Stop(); idle.Start(); }

    void Moved(object? s, EventArgs e) => Place();
    public void Place()
    {
        if (Owner is not { WindowState: not WindowState.Minimized } || PresentationSource.FromVisual(video) is null || video.ActualWidth < 1) return; var h = new WindowInteropHelper(this).EnsureHandle(); double scale = VisualTreeHelper.GetDpi(video).DpiScaleX;
        var at = video.PointToScreen(new()); int w = (int)(video.ActualWidth * scale), all = (int)(video.ActualHeight * scale), high = Math.Min(all, (int)(260 * scale)); Native.SetWindowPos(h, 0, (int)at.X, (int)at.Y + all - high, w, high, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER);
    }
}
