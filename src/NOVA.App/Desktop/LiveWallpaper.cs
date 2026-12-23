using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Nova.App.Shell;
using Nova.Core;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Nova.App.Desktop;

/// <summary>Vídeo en bucle y sin sonido detrás de los iconos, en todos los monitores. Lo decodifica y lo dibuja la gráfica. Tiene su propio hilo: su ventana cuelga del escritorio de Windows y una espera de NOVA no debe frenarlo.</summary>
sealed class LiveWallpaper
{
    static LiveWallpaper? current;

    /// <summary>Si ya se está viendo ese vídeo, sigue por donde iba.</summary>
    public static void Show(string file, Action failed)
    {
        if (current is { } c && c.file == file && c.thread.IsAlive) return;
        Hide(); current = new(file, failed);
    }
    public static void Hide() { current?.dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); current = null; }

    /// <summary>Nada que ver: algo a pantalla completa delante (un juego, una película) o todos los monitores tapados.</summary>
    internal static bool Covered(nint front, IReadOnlyList<(System.Drawing.Rectangle Bounds, System.Drawing.Rectangle Work)> monitors)
    {
        if (monitors.Any(m => WindowTracker.IsFullscreen(front, m.Bounds))) return true;
        var open = monitors.Select(m => m.Work).ToList();
        Native.EnumWindows((h, _) =>
        {
            if (WindowTracker.Hides(h) && Native.GetWindowRect(h, out var r)) open.RemoveAll(m => r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom);
            return open.Count > 0;
        }, 0);
        return open.Count == 0;
    }

    readonly string file; readonly Action failed; readonly Thread thread; readonly Dispatcher dispatcher;
    HwndSource? host; MediaPlayer? player; Compositor? compositor; ContainerVisual? root; CompositionSurfaceBrush? brush; DesktopWindowTarget? target; MediaSource? source; MediaPlayerSurface? surface;
    nint progman, icons; string layout = ""; bool locked, paused;

    LiveWallpaper(string file, Action failed)
    {
        (this.file, this.failed) = (file, failed); var ready = new TaskCompletionSource<Dispatcher>();
        thread = new(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Run(); }) { IsBackground = true, Name = "NOVA fondo" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); dispatcher = ready.Task.Result;
    }

    void Run()
    {
        SessionSwitchEventHandler session = (_, e) => { if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock) locked = e.Reason == SessionSwitchReason.SessionLock; };
        try
        {
            if (!Build()) { Log.Info("Fondo animado: Windows no tiene listo el escritorio"); return; }
            SystemEvents.SessionSwitch += session;
            _ = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Watch(), Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }
        catch (Exception ex) { Log.Error("Fondo animado", ex); } // un fallo aquí deja la imagen fija, no cierra NOVA
        finally
        {
            SystemEvents.SessionSwitch -= session;
            if (player is not null) player.Source = null; source?.Dispose(); surface?.Dispose(); player?.Dispose(); brush?.Dispose(); target?.Dispose(); compositor?.Dispose(); if (host is { IsDisposed: false }) host.Dispose();
        }
    }

    bool Build()
    {
        // Pide al Explorador la capa que hay entre el fondo y los iconos. En Windows 11 reciente está dentro de Progman; antes era una ventana aparte.
        progman = Native.FindWindow("Progman", null); Native.SendMessageTimeout(progman, 0x052C, 0, 0, 0, 1000, out _);
        icons = DesktopShell.IconHost(); if (icons == 0) return false;
        nint parent = progman; if (Native.FindWindowEx(progman, 0, "WorkerW", null) == 0) { parent = Native.FindWindowEx(0, GetParent(icons), "WorkerW", null); icons = 0; if (parent == 0) return false; }
        Native.GetWindowRect(parent, out var r);
        host = new(new HwndSourceParameters("NOVA Fondo")
        {
            ParentWindow = parent, Width = r.Width, Height = r.Height, PositionX = 0, PositionY = 0, WindowStyle = 0x40000000 | 0x10000000 | 0x04000000, // hija, visible
            ExtendedWindowStyle = Native.WS_EX_NOACTIVATE | 0x20 | 0x200000, // los clics pasan; sin memoria propia, dibuja la composición
        });

        if (CreateDispatcherQueueController(new() { size = Marshal.SizeOf<QueueOptions>(), thread = 2, apartment = 0 }, out _) is var hr and < 0) Marshal.ThrowExceptionForHR(hr);
        compositor = new(); compositor.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(host.Handle, false, out var raw); target = DesktopWindowTarget.FromAbi(raw); Marshal.Release(raw);
        player = new() { IsLoopingEnabled = true, IsMuted = true, AutoPlay = true }; player.CommandManager.IsEnabled = false; // que no salga como música en los controles multimedia
        player.MediaFailed += (_, e) => { Log.Info($"Fondo animado: {e.Error} {e.ErrorMessage}"); failed(); dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); };
        player.MediaOpened += (_, _) => dispatcher.BeginInvoke(() =>
        {
            var fade = compositor.CreateScalarKeyFrameAnimation(); fade.InsertKeyFrame(1, 1); fade.Duration = TimeSpan.FromMilliseconds(600); root!.StartAnimation("Opacity", fade);
        });
        root = compositor.CreateContainerVisual(); root.Opacity = 0; target.Root = root;
        var biggest = System.Windows.Forms.Screen.AllScreens.MaxBy(s => s.Bounds.Width * s.Bounds.Height)!.Bounds; player.SetSurfaceSize(new(biggest.Width, biggest.Height));
        brush = compositor.CreateSurfaceBrush((surface = player.GetSurface(compositor)).CompositionSurface); brush.Stretch = CompositionStretch.UniformToFill;
        Place(); player.Source = source = MediaSource.CreateFromUri(new(file)); return true;
    }

    /// <summary>Un recuadro por monitor; se rehace si cambian de sitio o de tamaño.</summary>
    void Place()
    {
        var screens = System.Windows.Forms.Screen.AllScreens; Native.GetWindowRect(GetParent(host!.Handle), out var r); var now = $"{r.Left},{r.Top},{r.Right},{r.Bottom}|" + string.Join("|", screens.Select(s => s.Bounds));
        // El Explorador puede volver a poner su fondo encima al cambiarlo.
        if (now == layout && (icons == 0 || GetWindow(icons, 2) == host.Handle)) return;
        Native.SetWindowPos(host.Handle, icons, 0, 0, r.Width, r.Height, Native.SWP_NOACTIVATE); if (now == layout) return;
        layout = now; root!.Children.RemoveAll();
        foreach (var s in screens) { var v = compositor!.CreateSpriteVisual(); v.Brush = brush; v.Size = new(s.Bounds.Width, s.Bounds.Height); v.Offset = new(s.Bounds.Left - r.Left, s.Bounds.Top - r.Top, 0); root.Children.InsertAtTop(v); }
    }

    // shortcut: no sabe si la pantalla se ha apagado sola sin bloquear la sesión; ahí sigue reproduciendo. Para eso haría falta RegisterPowerSettingNotification.
    void Watch()
    {
        if (host is not { IsDisposed: false }) { dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); return; } // se cerró el Explorador; al volver, NOVA lo pone otra vez
        Place(); var s = App.Settings.Look.Wallpaper;
        bool stop = locked || s.PauseOnBattery && System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline
            || s.PauseWhenCovered && Covered(Native.GetForegroundWindow(), [.. System.Windows.Forms.Screen.AllScreens.Select(x => (x.Bounds, x.WorkingArea))]);
        if (stop == paused) return;
        paused = stop; if (stop) player!.Pause(); else player!.Play();
    }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop { void CreateDesktopWindowTarget(nint hwnd, bool topmost, out nint target); }
    struct QueueOptions { public int size, thread, apartment; }
    [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);
    [DllImport("user32.dll")] static extern nint GetParent(nint h);
    [DllImport("user32.dll")] static extern nint GetWindow(nint h, uint cmd);
}
