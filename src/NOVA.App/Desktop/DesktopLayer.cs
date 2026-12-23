using System.Windows;
using System.Windows.Interop;
using Nova.App.Shell;

namespace Nova.App.Desktop;

/// <summary>Pega una ventana al escritorio: por debajo de las demás y sin quitar el foco. Con el escritorio delante (Win+D) se sigue viendo.</summary>
static class DesktopLayer
{
    /// <param name="keyboard">true si dentro se escribe y necesita el foco.</param>
    public static void Attach(Window w, bool keyboard)
    {
        void Layer()
        {
            // Se pregunta a Windows: tras un clic, WPF sigue dando por activa la ventana aunque ya haya otra delante, y se quedaba encima de todo.
            var h = new WindowInteropHelper(w).Handle; var front = Native.GetForegroundWindow(); if (h == 0 || h == front) return;
            bool desktop = Native.ClassName(front) is "Progman" or "WorkerW";
            Native.SetWindowPos(h, desktop ? -1 : 1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle; Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | (keyboard ? 0 : Native.WS_EX_NOACTIVATE));
            if (!keyboard) HwndSource.FromHwnd(h)!.AddHook((nint _, int msg, nint _, nint _, ref bool handled) => { if (msg != Native.WM_MOUSEACTIVATE) return 0; handled = true; return 3; });
        };
        w.Loaded += (_, _) => Layer(); w.Deactivated += (_, _) => Layer();
        App.Hub.ForegroundChanged += Layer; w.Closed += (_, _) => App.Hub.ForegroundChanged -= Layer;
    }
}
