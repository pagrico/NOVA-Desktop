using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Nova.App.Shell;

namespace Nova.App.Desktop;

/// <summary>Pega una ventana al escritorio: por debajo de las demás y sin quitar el foco. Al mostrar el escritorio (Win+D) se sigue viendo.</summary>
static class DesktopLayer
{
    static bool raised; static event Action? RaisedChanged;
    /// <summary>Si el escritorio ya estaba activo (se había pulsado el fondo), Windows no avisa de que Win+D lo sube. Solo se mira mientras está activo.</summary>
    static readonly DispatcherTimer watch = new(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Look(), Application.Current.Dispatcher) { IsEnabled = false };
    static DesktopLayer() => App.Hub.ForegroundChanged += Look;

    static void Look()
    {
        var front = Native.GetForegroundWindow(); bool active = IsDesktop(front), now = active && WindowTracker.DesktopRaised(front);
        watch.IsEnabled = active; if (now != raised) { raised = now; RaisedChanged?.Invoke(); }
    }
    static bool IsDesktop(nint h) => Native.ClassName(h) is "Progman" or "WorkerW";

    /// <param name="keyboard">true si dentro se escribe y necesita el foco.</param>
    public static void Attach(Window w, bool keyboard)
    {
        void Layer()
        {
            // Se pregunta a Windows: tras un clic, WPF sigue dando por activa la ventana aunque ya haya otra delante, y se quedaba encima de todo.
            var h = new WindowInteropHelper(w).Handle; var front = Native.GetForegroundWindow(); if (h == 0 || h == front) return;
            bool desktop = IsDesktop(front) && WindowTracker.DesktopRaised(front);
            Native.SetWindowPos(h, desktop ? -1 : 1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        Native.NoUserClose(w);
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle; Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | (keyboard ? 0 : Native.WS_EX_NOACTIVATE));
            if (!keyboard) HwndSource.FromHwnd(h)!.AddHook((nint _, int msg, nint _, nint _, ref bool handled) => { if (msg != Native.WM_MOUSEACTIVATE) return 0; handled = true; return 3; });
        };
        w.Loaded += (_, _) => Layer(); w.IsVisibleChanged += (_, _) => Layer(); w.Deactivated += (_, _) => Layer();
        App.Hub.ForegroundChanged += Layer; RaisedChanged += Layer; w.Closed += (_, _) => { App.Hub.ForegroundChanged -= Layer; RaisedChanged -= Layer; };
    }
}
