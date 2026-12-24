using System.Runtime.InteropServices;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Nova.App.Ui;

/// <summary>El compositor de Windows dentro de una ventana normal: es lo que deja que la gráfica dibuje el vídeo sin pasar por WPF.</summary>
static class Composition
{
    [ThreadStatic] static bool queued;
    public static Compositor Create()
    {
        // Un hilo solo admite una cola.
        if (!queued && Windows.System.DispatcherQueue.GetForCurrentThread() is null) { if (CreateDispatcherQueueController(new() { size = Marshal.SizeOf<QueueOptions>(), thread = 2, apartment = 0 }, out _) is var hr and < 0) Marshal.ThrowExceptionForHR(hr); }
        queued = true; return new();
    }
    public static DesktopWindowTarget Target(Compositor c, nint window)
    { c.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(window, false, out var raw); var t = DesktopWindowTarget.FromAbi(raw); Marshal.Release(raw); return t; }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop { void CreateDesktopWindowTarget(nint hwnd, bool topmost, out nint target); }
    struct QueueOptions { public int size, thread, apartment; }
    [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);
}
