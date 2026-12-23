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
using Rectangle = System.Drawing.Rectangle;
using Screen = System.Windows.Forms.Screen;

namespace Nova.App.Desktop;

/// <summary>Vídeos en bucle y sin sonido detrás de los iconos, en los monitores que se pidan. Los decodifica y los dibuja la gráfica. Tiene su propio hilo: su ventana cuelga del escritorio de Windows y una espera de NOVA no debe frenarlo.</summary>
sealed class LiveWallpaper
{
    static LiveWallpaper? current;

    /// <summary>Los vídeos que ya se están viendo siguen por donde iban.</summary>
    public static void Show(IReadOnlyList<(Rectangle Monitor, string File)> wanted, Action failed)
    {
        if (wanted.Count == 0) Hide();
        else if (current is { } c && c.thread.IsAlive && !c.dispatcher.HasShutdownStarted) c.dispatcher.BeginInvoke(() => c.Update(wanted));
        else current = new(wanted, failed);
    }
    public static void Hide() { current?.dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); current = null; }

    /// <summary>Los monitores donde se ve el escritorio: ninguno con algo a pantalla completa delante (un juego, una película), y si no, los que no tape una ventana.</summary>
    static List<Rectangle> Visible(nint front, IReadOnlyList<Rectangle> monitors)
    {
        if (Screen.AllScreens.Any(s => WindowTracker.IsFullscreen(front, s.Bounds))) return [];
        var open = monitors.Select(m => (Bounds: m, Work: Screen.FromRectangle(m).WorkingArea)).ToList();
        Native.EnumWindows((h, _) =>
        {
            if (WindowTracker.Hides(h) && Native.GetWindowRect(h, out var r)) open.RemoveAll(m => r.Left <= m.Work.Left && r.Top <= m.Work.Top && r.Right >= m.Work.Right && r.Bottom >= m.Work.Bottom);
            return open.Count > 0;
        }, 0);
        return [.. open.Select(m => m.Bounds)];
    }

    /// <summary>Un vídeo; si está en varios monitores se decodifica una sola vez.</summary>
    sealed class Film : IDisposable
    {
        readonly MediaPlayer player = new() { IsLoopingEnabled = true, IsMuted = true, AutoPlay = true };
        readonly MediaSource source; readonly MediaPlayerSurface surface; bool paused;
        public readonly CompositionSurfaceBrush Brush; public readonly ContainerVisual Layer;

        public Film(string file, Compositor compositor, Dispatcher dispatcher, Action failed)
        {
            player.CommandManager.IsEnabled = false; // que no salga como música en los controles multimedia
            var biggest = Screen.AllScreens.MaxBy(s => s.Bounds.Width * s.Bounds.Height)!.Bounds; player.SetSurfaceSize(new(biggest.Width, biggest.Height));
            surface = player.GetSurface(compositor); Brush = compositor.CreateSurfaceBrush(surface.CompositionSurface); Brush.Stretch = CompositionStretch.UniformToFill;
            Layer = compositor.CreateContainerVisual(); Layer.Opacity = 0;
            player.MediaFailed += (_, e) => { Log.Info($"Fondo animado: {e.Error} {e.ErrorMessage}"); dispatcher.BeginInvoke(failed); };
            player.MediaOpened += (_, _) => dispatcher.BeginInvoke(() => { var fade = compositor.CreateScalarKeyFrameAnimation(); fade.InsertKeyFrame(1, 1); fade.Duration = TimeSpan.FromMilliseconds(600); Layer.StartAnimation("Opacity", fade); });
            player.Source = source = MediaSource.CreateFromUri(new(file));
        }
        public void Pause(bool stop) { if (stop == paused) return; paused = stop; if (stop) player.Pause(); else player.Play(); }
        public void Dispose() { player.Source = null; source.Dispose(); surface.Dispose(); player.Dispose(); Brush.Dispose(); }
    }

    readonly Action failed; readonly Thread thread; readonly Dispatcher dispatcher; readonly Dictionary<string, Film> films = [];
    IReadOnlyList<(Rectangle Monitor, string File)> wanted;
    HwndSource? host; Compositor? compositor; ContainerVisual? root; DesktopWindowTarget? target;
    nint icons; string layout = ""; bool locked;

    LiveWallpaper(IReadOnlyList<(Rectangle, string)> wanted, Action failed)
    {
        (this.wanted, this.failed) = (wanted, failed); var ready = new TaskCompletionSource<Dispatcher>();
        thread = new(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Run(); }) { IsBackground = true, Name = "NOVA fondo" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); dispatcher = ready.Task.Result;
    }

    void Run()
    {
        SessionSwitchEventHandler session = (_, e) => { if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock) locked = e.Reason == SessionSwitchReason.SessionLock; };
        try
        {
            if (!Build()) { Log.Info("Fondo animado: Windows no tiene listo el escritorio"); return; }
            Update(wanted); SystemEvents.SessionSwitch += session;
            _ = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Watch(), Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }
        catch (Exception ex) { Log.Error("Fondo animado", ex); } // un fallo aquí deja la imagen fija, no cierra NOVA
        finally
        {
            SystemEvents.SessionSwitch -= session;
            foreach (var f in films.Values) f.Dispose();
            target?.Dispose(); compositor?.Dispose(); if (host is { IsDisposed: false }) host.Dispose();
        }
    }

    bool Build()
    {
        // Pide al Explorador la capa que hay entre el fondo y los iconos. En Windows 11 reciente está dentro de Progman; antes era una ventana aparte.
        var parent = Native.FindWindow("Progman", null); Native.SendMessageTimeout(parent, 0x052C, 0, 0, 0, 1000, out _);
        icons = DesktopShell.IconHost(); if (icons == 0) return false;
        if (Native.FindWindowEx(parent, 0, "WorkerW", null) == 0) { parent = Native.FindWindowEx(0, GetParent(icons), "WorkerW", null); icons = 0; if (parent == 0) return false; }
        Native.GetWindowRect(parent, out var r);
        host = new(new HwndSourceParameters("NOVA Fondo")
        {
            ParentWindow = parent, Width = r.Width, Height = r.Height, PositionX = 0, PositionY = 0, WindowStyle = 0x40000000 | 0x10000000 | 0x04000000, // hija, visible
            ExtendedWindowStyle = Native.WS_EX_NOACTIVATE | 0x20 | 0x200000, // los clics pasan; sin memoria propia, dibuja la composición
        });
        if (CreateDispatcherQueueController(new() { size = Marshal.SizeOf<QueueOptions>(), thread = 2, apartment = 0 }, out _) is var hr and < 0) Marshal.ThrowExceptionForHR(hr);
        compositor = new(); compositor.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(host.Handle, false, out var raw); target = DesktopWindowTarget.FromAbi(raw); Marshal.Release(raw);
        root = compositor.CreateContainerVisual(); target.Root = root; return true;
    }

    void Update(IReadOnlyList<(Rectangle Monitor, string File)> now)
    {
        wanted = now;
        foreach (var (file, film) in films.Where(f => now.All(w => w.File != f.Key)).ToList()) { root!.Children.Remove(film.Layer); film.Dispose(); films.Remove(file); }
        if (now.Count == 0) { dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); return; }
        foreach (var file in now.Select(w => w.File).Distinct().Where(f => !films.ContainsKey(f)))
        {
            // Si uno falla se quita solo ese: debajo está su imagen fija.
            var film = films[file] = new(file, compositor!, dispatcher, () => { failed(); Update([.. wanted.Where(w => w.File != file)]); }); root!.Children.InsertAtTop(film.Layer);
        }
        layout = ""; Place(); Watch();
    }

    /// <summary>Ajusta la ventana al escritorio y pone un recuadro por monitor.</summary>
    void Place()
    {
        Native.GetWindowRect(GetParent(host!.Handle), out var r); var now = $"{r.Left},{r.Top},{r.Right},{r.Bottom}";
        // El Explorador puede volver a poner su fondo encima al cambiarlo.
        if (now == layout && (icons == 0 || GetWindow(icons, 2) == host.Handle)) return;
        Native.SetWindowPos(host.Handle, icons, 0, 0, r.Width, r.Height, Native.SWP_NOACTIVATE); if (now == layout) return;
        layout = now; foreach (var f in films.Values) f.Layer.Children.RemoveAll();
        foreach (var (m, file) in wanted) { var v = compositor!.CreateSpriteVisual(); v.Brush = films[file].Brush; v.Size = new(m.Width, m.Height); v.Offset = new(m.Left - r.Left, m.Top - r.Top, 0); films[file].Layer.Children.InsertAtTop(v); }
    }

    // shortcut: no sabe si la pantalla se ha apagado sola sin bloquear la sesión; ahí sigue reproduciendo. Para eso haría falta RegisterPowerSettingNotification.
    void Watch()
    {
        if (host is not { IsDisposed: false }) { dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); return; } // se cerró el Explorador; al volver, NOVA lo pone otra vez
        Place(); var s = App.Settings.Look.Wallpaper; var all = wanted.Select(w => w.Monitor).ToList();
        bool stop = locked || s.PauseOnBattery && System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;
        var seen = stop ? [] : s.PauseWhenCovered ? Visible(Native.GetForegroundWindow(), all) : all;
        foreach (var (file, film) in films) film.Pause(!wanted.Any(w => w.File == file && seen.Contains(w.Monitor)));
    }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop { void CreateDesktopWindowTarget(nint hwnd, bool topmost, out nint target); }
    struct QueueOptions { public int size, thread, apartment; }
    [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);
    [DllImport("user32.dll")] static extern nint GetParent(nint h);
    [DllImport("user32.dll")] static extern nint GetWindow(nint h, uint cmd);
}
